<#
.SYNOPSIS
  Self-test of REA-ASSIST1: scripts/mcp/install-rea.ps1 installs the REA MCP server (npm rea-agents, exact version) under a throwaway
  owner root and prints only the POST /mcp/servers descriptor. Offline cases replace node and npm with PowerShell stubs (the documented
  -NodePath / -NpmPath parameters). The live case (criterion 1) runs the real npm only when the node on PATH meets the engines and
  `npm ping` reaches the registry; otherwise it prints "NOT RUN live ..." (never PASS). Prints PASS/FAIL per case, exits 1 on any FAIL.
  Run: powershell -NoProfile -File scripts/tests/rea-assist1-selftest.ps1 [-SkipLive]
#>
param([switch]$SkipLive)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$installer = Join-Path $repo 'scripts/mcp/install-rea.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-rea1-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$utf8 = New-Object Text.UTF8Encoding $false
# Before PS 7.3 an empty native argument is dropped; '""' reaches the child as an empty string there.
$emptyArg = if ($PSVersionTable.PSVersion -lt [version]'7.3') { '""' } else { '' }

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run-Installer([string[]]$ScriptArgs) {
    $errFile = Join-Path $tmp ('stderr-{0}.txt' -f [Guid]::NewGuid().ToString('N').Substring(0, 6))
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        $o = @(& powershell -NoProfile -File $installer @ScriptArgs 2> $errFile | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $p }
    $e = ''
    if (Test-Path -LiteralPath $errFile) { $e = [IO.File]::ReadAllText($errFile) }
    return [pscustomobject]@{ Code = $code; Out = $o; Err = $e }
}
function Write-Stub([string]$path, [string[]]$lines) { [IO.File]::WriteAllText($path, ($lines -join "`n") + "`n", $utf8) }
function Parse-Json([string[]]$lines) { try { return (($lines -join "`n") | ConvertFrom-Json) } catch { return $null } }

try {
    New-Item -ItemType Directory -Force -Path $tmp | Out-Null
    Check 'installer exists' (Test-Path -LiteralPath $installer)
    if (-not (Test-Path -LiteralPath $installer)) { exit 1 }

    # Stubs. node: prints a version. npm: records its arguments in npm-called.txt (next to the stub) and lays out a fake install in the cwd.
    $nodeOk = Join-Path $tmp 'node-ok.ps1'; Write-Stub $nodeOk @("Write-Output 'v24.22.1'", 'exit 0')
    $nodeOld = Join-Path $tmp 'node-old.ps1'; Write-Stub $nodeOld @("Write-Output 'v22.22.0'", 'exit 0')
    $npmBody = @(
        'param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest)',
        '[IO.File]::WriteAllText((Join-Path $PSScriptRoot ''npm-called.txt''), ($Rest -join ''|''))',
        '$want = ([IO.File]::ReadAllText((Join-Path (Get-Location).Path ''package.json'')) | ConvertFrom-Json).dependencies.''rea-agents''',
        '$pkg = Join-Path (Get-Location).Path ''node_modules/rea-agents''',
        'New-Item -ItemType Directory -Force -Path (Join-Path $pkg ''scripts'') | Out-Null',
        '[IO.File]::WriteAllText((Join-Path (Get-Location).Path ''package-lock.json''), ''{"lockfileVersion":3}'')')
    $npmOk = Join-Path $tmp 'npm-ok.ps1'
    Write-Stub $npmOk ($npmBody + @('[IO.File]::WriteAllText((Join-Path $pkg ''package.json''), (''{"name":"rea-agents","version":"'' + $want + ''"}''))', '[IO.File]::WriteAllText((Join-Path $pkg ''scripts/rea.mjs''), ''// stub'')', 'exit 0'))
    $npmWrongVer = Join-Path $tmp 'npm-wrongver.ps1'
    Write-Stub $npmWrongVer ($npmBody + @('[IO.File]::WriteAllText((Join-Path $pkg ''package.json''), ''{"name":"rea-agents","version":"6.7.0"}'')', '[IO.File]::WriteAllText((Join-Path $pkg ''scripts/rea.mjs''), ''// stub'')', 'exit 0'))
    $npmNoMjs = Join-Path $tmp 'npm-nomjs.ps1'
    Write-Stub $npmNoMjs ($npmBody + @('[IO.File]::WriteAllText((Join-Path $pkg ''package.json''), (''{"name":"rea-agents","version":"'' + $want + ''"}''))', 'exit 0'))
    $npmFail = Join-Path $tmp 'npm-fail.ps1'; Write-Stub $npmFail @('exit 7')
    $called = Join-Path $tmp 'npm-called.txt'

    # Criterion 2 + hostile (malformed, oversize, injection): a bad -Version fails before any write or npm call.
    $root = Join-Path $tmp 'root-badver'
    foreach ($bad in @('latest', '^6', '6.8.0;calc', $emptyArg, '6.8', '6.8.0-beta', ('1' * 5000))) {
        $label = if ($bad.Length -gt 20) { 'oversize' } elseif ($bad -eq $emptyArg) { 'empty' } else { "'$bad'" }
        $r = Run-Installer @('-OwnerRoot', $root, '-Version', $bad, '-NodePath', $nodeOk, '-NpmPath', $npmOk)
        Check "version $label`: exit 2" ($r.Code -eq 2) "exit $($r.Code) $($r.Err)"
        Check "version $label`: no folder, no npm call, no stdout" ((-not (Test-Path -LiteralPath $root)) -and (-not (Test-Path -LiteralPath $called)) -and $r.Out.Count -eq 0)
    }

    # Criterion 3: -OwnerRoot missing or empty fails without creating folders.
    # The installer runs from an empty cwd, so a relative fallback ('' -> cwd) would show up there.
    $cwd = Join-Path $tmp 'cwd-empty'
    New-Item -ItemType Directory -Force -Path $cwd | Out-Null
    foreach ($argsCase in @(@{ n = 'missing'; a = @('-NodePath', $nodeOk, '-NpmPath', $npmOk) }, @{ n = 'empty'; a = @('-OwnerRoot', $emptyArg, '-NodePath', $nodeOk, '-NpmPath', $npmOk) }, @{ n = 'blank'; a = @('-OwnerRoot', '   ', '-NodePath', $nodeOk, '-NpmPath', $npmOk) })) {
        Push-Location -LiteralPath $cwd
        try { $r = Run-Installer $argsCase.a } finally { Pop-Location }
        Check "owner root $($argsCase.n): exit 2" ($r.Code -eq 2) "exit $($r.Code) $($r.Err)"
        Check "owner root $($argsCase.n): nothing created, no npm call, no stdout" ((@(Get-ChildItem -LiteralPath $cwd -Force).Count -eq 0) -and -not (Test-Path -LiteralPath $called) -and $r.Out.Count -eq 0)
    }

    # Node engines: too old or missing -> exit 2, nothing installed.
    $root = Join-Path $tmp 'root-oldnode'
    $r = Run-Installer @('-OwnerRoot', $root, '-NodePath', $nodeOld, '-NpmPath', $npmOk)
    Check 'node v22.22.0: exit 2' ($r.Code -eq 2) "exit $($r.Code) $($r.Err)"
    Check 'node v22.22.0: no npm call, no stdout' ((-not (Test-Path -LiteralPath $called)) -and $r.Out.Count -eq 0)
    $r = Run-Installer @('-OwnerRoot', $root, '-NodePath', (Join-Path $tmp 'no-such-node'), '-NpmPath', $npmOk)
    Check 'node missing: exit 2' ($r.Code -eq 2) "exit $($r.Code)"

    # Criterion 4: wrong installed version, missing rea.mjs, npm failure -> non-zero, no descriptor.
    foreach ($c in @(@{ n = 'wrong version'; npm = $npmWrongVer; why = 'differs from 6\.8\.0' }, @{ n = 'missing rea.mjs'; npm = $npmNoMjs; why = 'rea\.mjs missing' }, @{ n = 'npm fails'; npm = $npmFail; why = 'npm install exited 7' })) {
        $root = Join-Path $tmp ('root-' + ($c.n -replace '\W', ''))
        $r = Run-Installer @('-OwnerRoot', $root, '-NodePath', $nodeOk, '-NpmPath', $c.npm)
        Check "$($c.n): exit 1 for that reason" ($r.Code -eq 1 -and $r.Err -match $c.why) "exit $($r.Code) $($r.Err)"
        Check "$($c.n): no descriptor on stdout" ($r.Out.Count -eq 0) ($r.Out -join ' | ')
    }

    # Good stub install (path with space and non-ASCII), twice (replay is idempotent): descriptor shape for POST /mcp/servers.
    $root = Join-Path $tmp ("owner root " + [char]0x00E8 + [char]0x0416)
    foreach ($round in 1, 2) {
        if (Test-Path -LiteralPath $called) { Remove-Item -LiteralPath $called -Force }
        $r = Run-Installer @('-OwnerRoot', $root, '-NodePath', $nodeOk, '-NpmPath', $npmOk)
        Check "stub install round $round`: exit 0" ($r.Code -eq 0) "exit $($r.Code) $($r.Err)"
        $d = Parse-Json $r.Out
        Check "stub install round $round`: stdout is only the JSON descriptor" ($null -ne $d) ($r.Out -join ' | ')
        Check "stub install round $round`: stdout is ASCII (non-ASCII escaped)" (($r.Out -join '') -notmatch '[^\x00-\x7F]') ($r.Out -join ' | ')
        if ($null -ne $d) {
            $mjs = [IO.Path]::GetFullPath((Join-Path $root 'rea/node_modules/rea-agents/scripts/rea.mjs'))
            Check "round $round`: id/name rea, transport stdio" ($d.id -eq 'rea' -and $d.name -eq 'rea' -and $d.transport -eq 'stdio')
            Check "round $round`: command is the absolute node path" ($d.command -eq [IO.Path]::GetFullPath($nodeOk)) "$($d.command)"
            Check "round $round`: arguments = [rea.mjs under owner root, mcp]" (@($d.arguments).Count -eq 2 -and @($d.arguments)[0] -eq $mjs -and @($d.arguments)[1] -eq 'mcp') (@($d.arguments) -join ' ')
            Check "round $round`: no environment, no url" ((@($d.PSObject.Properties.Name) | Where-Object { $_ -match 'env|url' }).Count -eq 0) (@($d.PSObject.Properties.Name) -join ',')
        }
        $npmArgs = if (Test-Path -LiteralPath $called) { [IO.File]::ReadAllText($called) } else { '' }
        Check "round $round`: npm got the argument array, install scripts off" ($npmArgs -eq 'install|--save-exact|--no-audit|--no-fund|--ignore-scripts') $npmArgs
        $pj = Join-Path $root 'rea/package.json'
        $deps = if (Test-Path -LiteralPath $pj) { ([IO.File]::ReadAllText($pj) | ConvertFrom-Json).dependencies } else { $null }
        Check "round $round`: package.json pins only rea-agents 6.8.0" ($null -ne $deps -and @($deps.PSObject.Properties).Count -eq 1 -and $deps.'rea-agents' -eq '6.8.0')
        Check "round $round`: package-lock.json present" (Test-Path -LiteralPath (Join-Path $root 'rea/package-lock.json'))
    }

    # Owner opt-in: -AllowInstallScripts drops --ignore-scripts.
    if (Test-Path -LiteralPath $called) { Remove-Item -LiteralPath $called -Force }
    $r = Run-Installer @('-OwnerRoot', (Join-Path $tmp 'root-scripts'), '-NodePath', $nodeOk, '-NpmPath', $npmOk, '-AllowInstallScripts')
    $npmArgs = if (Test-Path -LiteralPath $called) { [IO.File]::ReadAllText($called) } else { '' }
    Check 'allow install scripts: exit 0, plain install args' ($r.Code -eq 0 -and $npmArgs -eq 'install|--save-exact|--no-audit|--no-fund') "exit $($r.Code) $npmArgs"

    # Path abuse: a symlinked owner root is refused before anything is created through it.
    $target = Join-Path $tmp 'link-target'
    New-Item -ItemType Directory -Force -Path $target | Out-Null
    $linkRoot = Join-Path $tmp 'root-link'
    $linked = $false
    try { New-Item -ItemType SymbolicLink -Path $linkRoot -Target $target -ErrorAction Stop | Out-Null; $linked = $true } catch { }
    # Windows without symlink privilege: a junction needs none.
    if (-not $linked -and [IO.Path]::DirectorySeparatorChar -eq '\') { try { New-Item -ItemType Junction -Path $linkRoot -Target $target -ErrorAction Stop | Out-Null; $linked = $true } catch { } }
    if (-not $linked) { Write-Output 'NOT RUN symlinked owner root (could not create a symlink or junction)' }
    else {
        if (Test-Path -LiteralPath $called) { Remove-Item -LiteralPath $called -Force }
        $r = Run-Installer @('-OwnerRoot', $linkRoot, '-NodePath', $nodeOk, '-NpmPath', $npmOk)
        Check 'symlinked owner root: exit 1, link refused' ($r.Code -eq 1 -and $r.Err -match 'is a link') "exit $($r.Code) $($r.Err)"
        Check 'symlinked owner root: nothing created in the target, no npm call' ((@(Get-ChildItem -LiteralPath $target -Force).Count -eq 0) -and -not (Test-Path -LiteralPath $called) -and $r.Out.Count -eq 0)
        Remove-Item -LiteralPath $linkRoot -Force
    }

    # Criterion 1 (live): real node + npm + registry.
    $liveWhy = ''
    $realNode = Get-Command node -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($SkipLive) { $liveWhy = '-SkipLive' }
    elseif ($null -eq $realNode) { $liveWhy = 'node not on PATH' }
    else {
        $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $null = & npm ping 2>&1
        $pingCode = $LASTEXITCODE
        $ErrorActionPreference = $p
        if ($pingCode -ne 0) { $liveWhy = 'npm registry not reachable' }
    }
    if ($liveWhy) { Write-Output "NOT RUN live install ($liveWhy)" }
    else {
        $root = Join-Path $tmp 'live'
        $r = Run-Installer @('-OwnerRoot', $root)
        if ($r.Code -eq 2 -and $r.Err -match 'engines') { Write-Output "NOT RUN live install (node on PATH below the rea-agents engines)" }
        else {
            Check 'live: exit 0' ($r.Code -eq 0) "exit $($r.Code) $(($r.Err -split "`n" | Select-Object -Last 3) -join ' | ')"
            Check 'live: package-lock.json with integrity' ((Test-Path -LiteralPath (Join-Path $root 'rea/package-lock.json')) -and ([IO.File]::ReadAllText((Join-Path $root 'rea/package-lock.json')) -match '"integrity"'))
            $d = Parse-Json $r.Out
            Check 'live: valid JSON descriptor' ($null -ne $d) ($r.Out -join ' | ')
            if ($null -ne $d) {
                $rootFull = [IO.Path]::GetFullPath($root)
                Check 'live: rea.mjs under the owner root and present' ("$(@($d.arguments)[0])".StartsWith($rootFull + [IO.Path]::DirectorySeparatorChar) -and (Test-Path -LiteralPath @($d.arguments)[0] -PathType Leaf)) "$(@($d.arguments)[0])"
                Check 'live: command is the real node' ($d.command -eq $realNode.Source) "$($d.command)"
            }
        }
    }
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:fails -gt 0) { Write-Output "REA-ASSIST1 SELFTEST: $($script:fails) FAIL"; exit 1 }
Write-Output 'REA-ASSIST1 SELFTEST: all PASS'
exit 0
