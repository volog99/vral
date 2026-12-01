<#
.SYNOPSIS
  ARCH1 self-test of scripts/hooks/pre-commit (gitleaks secret scan on staged changes). Works in a throwaway git repo under the temp dir,
  installs the hook there through core.hooksPath and commits for real. The test secret is built at runtime (no secret-looking literal here).
  Cases: clean commit passes; a staged secret blocks the commit and is never printed; the secret is blocked even next to clean files;
  gitleaks missing from PATH fails closed. FORMATHOOK1 cases 5-9: staged .cs files go to dotnet format whitespace only after a clean scan,
  never without .cs, as single intact arguments; bad formatting blocks; dotnet missing fails closed.
  PASS/FAIL per case, exit 1 on any FAIL. Needs gitleaks and dotnet installed (a missing tool is a FAIL, not a skip).
#>
$ErrorActionPreference = 'Stop'
$hook = Join-Path (Join-Path (Split-Path $PSScriptRoot -Parent) 'hooks') 'pre-commit'
$script:fails = 0
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}

$gl = Get-Command gitleaks -ErrorAction SilentlyContinue
$glDir = if ($gl) { Split-Path $gl.Source -Parent } else { $null }
Check 'gitleaks is installed (the hook cannot be tested without it)' ($null -ne $glDir) 'install gitleaks (winget install --id Gitleaks.Gitleaks --exact, or the release binary)'
if (-not $glDir) { exit 1 }

$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-precommit-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$utf8 = New-Object System.Text.UTF8Encoding($false)
function G([string[]]$a, [hashtable]$envSet = @{}) {
    $saved = @{}
    foreach ($k in $envSet.Keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k); [Environment]::SetEnvironmentVariable($k, [string]$envSet[$k]) }
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        Push-Location $tmp
        $o = @(& git @a 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE
    }
    finally {
        Pop-Location; $ErrorActionPreference = $p
        foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k]) }
    }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n") }
}
try {
    New-Item -ItemType Directory -Force -Path (Join-Path $tmp 'hooks') | Out-Null
    [IO.File]::WriteAllText((Join-Path (Join-Path $tmp 'hooks') 'pre-commit'), ((Get-Content -Raw $hook) -replace "`r`n", "`n"), $utf8)
    if (-not $IsWindows -and $PSVersionTable.PSEdition -eq 'Core') { & chmod +x (Join-Path (Join-Path $tmp 'hooks') 'pre-commit') }
    [void](G @('init', '-q', '-b', 'main'))
    [void](G @('config', 'user.email', 'selftest@example.invalid')); [void](G @('config', 'user.name', 'selftest'))
    [void](G @('config', 'commit.gpgsign', 'false'))
    [void](G @('config', 'core.hooksPath', (Join-Path $tmp 'hooks')))

    # 1. clean tree passes
    [IO.File]::WriteAllText((Join-Path $tmp 'ok.txt'), "nothing secret here`n", $utf8)
    [void](G @('add', '--', 'ok.txt'))
    $r = G @('commit', '-q', '-m', 'clean')
    Check '1 clean staged change: commit passes' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"

    # 2. staged secret blocks the commit and is not echoed
    $secret = 'ghp_' + (([Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')).Substring(0, 36))
    [IO.File]::WriteAllText((Join-Path $tmp 'cfg.env'), "GITHUB_TOKEN=`"$secret`"`n", $utf8)
    [void](G @('add', '--', 'cfg.env'))
    $r = G @('commit', '-q', '-m', 'leak')
    Check '2 staged secret: commit is blocked (non-zero)' ($r.Code -ne 0) "code=$($r.Code) $($r.Text)"
    Check '2 the secret is never printed (redacted)' ($r.Text -notmatch [regex]::Escape($secret))
    $count = (G @('rev-list', '--count', 'HEAD')).Text.Trim()
    Check '2 no commit was created' ($count -eq '1') "commits=$count"

    # 3. secret next to a clean file still blocks; unstaging it lets the clean file through
    [IO.File]::WriteAllText((Join-Path $tmp 'ok2.txt'), "also fine`n", $utf8)
    [void](G @('add', '--', 'ok2.txt'))
    $r = G @('commit', '-q', '-m', 'mixed')
    Check '3 secret + clean file staged: still blocked' ($r.Code -ne 0)
    [void](G @('reset', '-q', '--', 'cfg.env'))
    $r = G @('commit', '-q', '-m', 'clean only')
    Check '3 after unstaging the secret the commit passes' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"

    # 4. fail closed: gitleaks not on PATH. PATH is built from a shim dir (git and sh only) plus the real git/sh dirs when those hold no gitleaks;
    # it is never a filter of the whole PATH, which could drop git or sh together with a gitleaks dir.
    [void](G @('add', '--', 'cfg.env'))
    $onWindows = ($PSVersionTable.PSEdition -ne 'Core') -or $IsWindows
    function ShimPath([string]$shim, [string[]]$tools, [string]$absent) {
        New-Item -ItemType Directory -Force -Path $shim | Out-Null
        $dirs = @($shim)
        foreach ($tool in $tools) {
            $cmd = Get-Command $tool -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
            if (-not $cmd) { continue }
            $real = $cmd.Source
            if ($onWindows) { [IO.File]::WriteAllText((Join-Path $shim "$tool.cmd"), "@`"$real`" %*`r`n", $utf8) }
            else { New-Item -ItemType SymbolicLink -Path (Join-Path $shim $tool) -Target $real | Out-Null }
            $dir = Split-Path $real -Parent
            if (-not (Get-ChildItem -LiteralPath $dir -Filter "$absent*" -ErrorAction SilentlyContinue)) { $dirs += $dir }
        }
        return ($dirs -join [IO.Path]::PathSeparator)
    }
    $path = ShimPath "$tmp-shim" @('git', 'sh') 'gitleaks'
    [void](G @('reset', '-q', '--', 'cfg.env'))
    [IO.File]::WriteAllText((Join-Path $tmp 'ok3.txt'), "fine too`n", $utf8)
    [void](G @('add', '--', 'ok3.txt'))
    $r = G @('commit', '-q', '-m', 'no gitleaks') @{ PATH = $path; LOCALAPPDATA = '' }
    Check '4 gitleaks missing: even a clean commit is refused (fail closed)' ($r.Code -ne 0 -and $r.Text.Contains('gitleaks not found')) "code=$($r.Code) $($r.Text)"

    # FORMATHOOK1: dotnet format whitespace on staged .cs files, after gitleaks. A fake dotnet (sh script, first on PATH) logs one argument per line.
    $fake = "$tmp-fake"; $log = Join-Path $fake 'dotnet.log'
    New-Item -ItemType Directory -Force -Path $fake | Out-Null
    [IO.File]::WriteAllText((Join-Path $fake 'dotnet'), "#!/bin/sh`nfor a in `"`$@`"; do printf '%s\n' `"`$a`"; done >> `"`$FAKE_DOTNET_LOG`"`n[ -n `"`$FAKE_DOTNET_ENVLOG`" ] && printf 'DOTNET_CLI_TELEMETRY_OPTOUT=%s\nDOTNET_NOLOGO=%s\n' `"`$DOTNET_CLI_TELEMETRY_OPTOUT`" `"`$DOTNET_NOLOGO`" > `"`$FAKE_DOTNET_ENVLOG`"`nexit `${FAKE_DOTNET_EXIT:-0}`n", $utf8)
    if (-not $onWindows) { & chmod +x (Join-Path $fake 'dotnet') }
    $fakeEnv = @{ PATH = $fake + [IO.Path]::PathSeparator + $env:PATH; FAKE_DOTNET_LOG = $log }
    $okCs = "class X`n{`n    void M() { }`n}`n"

    # 5. secret staged next to a .cs file: blocked by gitleaks, dotnet never called
    [IO.File]::WriteAllText((Join-Path $tmp 'A.cs'), $okCs, $utf8)
    [void](G @('add', '--', 'A.cs', 'cfg.env'))
    $r = G @('commit', '-q', '-m', 'secret and cs') $fakeEnv
    Check '5 secret + .cs staged: blocked and dotnet is not called' ($r.Code -ne 0 -and -not (Test-Path -LiteralPath $log)) "code=$($r.Code) $($r.Text)"
    [void](G @('reset', '-q', '--', 'cfg.env', 'A.cs'))

    # 6. no .cs staged: dotnet is not called
    [IO.File]::WriteAllText((Join-Path $tmp 'n.md'), "# note`n", $utf8)
    [void](G @('add', '--', 'n.md'))
    $r = G @('commit', '-q', '-m', 'md only') $fakeEnv
    Check '6 only .md staged: commit passes and dotnet is not called' ($r.Code -eq 0 -and -not (Test-Path -LiteralPath $log)) "code=$($r.Code) $($r.Text)"

    # 7. a .cs under 'a b/cafe-acute/' reaches dotnet as one intact argument, with the exact command shape.
    # The e-acute is built from its code point: this file has no BOM and Windows PowerShell 5.1 would misread a literal.
    $cafe = 'caf' + [char]0xE9
    $odd = Join-Path (Join-Path $tmp 'a b') $cafe
    New-Item -ItemType Directory -Force -Path $odd | Out-Null
    [IO.File]::WriteAllText((Join-Path $odd 'X.cs'), $okCs, $utf8)
    [void](G @('add', '--', 'a b'))
    $r = G @('commit', '-q', '-m', 'odd path') $fakeEnv
    $args7 = @(); if (Test-Path -LiteralPath $log) { $args7 = @([IO.File]::ReadAllLines($log, $utf8)) }
    $shape = ($args7.Count -eq 7) -and ($args7[0] -eq 'format') -and ($args7[1] -eq 'whitespace') -and ((($args7[3..5]) -join ' ') -eq '--folder --verify-no-changes --include')
    Check '7 odd path: dotnet format whitespace <root> --folder --verify-no-changes --include <file>' ($r.Code -eq 0 -and $shape) "code=$($r.Code) args=$($args7 -join '|')"
    Check '7 the file is one intact argument' ($args7.Count -eq 7 -and $args7[6] -eq "./a b/$cafe/X.cs") "args=$($args7 -join '|')"
    Check '7 the root is the repo top level' ($args7.Count -eq 7 -and [IO.Path]::GetFullPath($args7[2]).TrimEnd('/', '\') -eq [IO.Path]::GetFullPath($tmp).TrimEnd('/', '\')) "root=$($args7[2])"

    # 7b. a name starting with '-' is passed as ./name, never as an option
    [IO.File]::WriteAllText((Join-Path $tmp '-d.cs'), $okCs, $utf8)
    Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
    [void](G @('add', '--', '-d.cs'))
    $r = G @('commit', '-q', '-m', 'dash name') $fakeEnv
    $args7b = @(); if (Test-Path -LiteralPath $log) { $args7b = @([IO.File]::ReadAllLines($log, $utf8)) }
    Check '7b leading dash: the file arrives as ./-d.cs' ($r.Code -eq 0 -and $args7b.Count -eq 7 -and $args7b[6] -eq './-d.cs') "code=$($r.Code) args=$($args7b -join '|')"

    # 7c. a name starting with '@' is passed as ./name, never as a dotnet response file
    [IO.File]::WriteAllText((Join-Path $tmp '@r.cs'), $okCs, $utf8)
    Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
    [void](G @('add', '--', '@r.cs'))
    $r = G @('commit', '-q', '-m', 'at name') $fakeEnv
    $args7c = @(); if (Test-Path -LiteralPath $log) { $args7c = @([IO.File]::ReadAllLines($log, $utf8)) }
    Check '7c leading at-sign: the file arrives as ./@r.cs' ($r.Code -eq 0 -and $args7c.Count -eq 7 -and $args7c[6] -eq './@r.cs') "code=$($r.Code) args=$($args7c -join '|')"

    # 7d. a name git has to quote (here a tab; not creatable on Windows) is refused, dotnet not called
    if (-not $onWindows) {
        [IO.File]::WriteAllText((Join-Path $tmp "t`tb.cs"), $okCs, $utf8)
        Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
        [void](G @('add', '--', "t`tb.cs"))
        $r = G @('commit', '-q', '-m', 'tab name') $fakeEnv
        Check '7d git-quoted name: commit is refused and dotnet is not called' ($r.Code -ne 0 -and $r.Text.Contains('unsupported staged file name') -and -not (Test-Path -LiteralPath $log)) "code=$($r.Code) $($r.Text)"
        [void](G @('rm', '-q', '--cached', '--', "t`tb.cs"))
        Remove-Item -LiteralPath (Join-Path $tmp "t`tb.cs")
    }

    # 7d msys (FORMATHOOK1FIX1 LOW-1). Git for Windows sh rewrites an argument shaped like x=/y before dotnet.exe starts;
    # every name goes as ./name so MSYS leaves it alone. The fake dotnet fails like a real format violation.
    New-Item -ItemType Directory -Force -Path (Join-Path $tmp 'x=') | Out-Null
    [IO.File]::WriteAllText((Join-Path (Join-Path $tmp 'x=') 'y.cs'), "class Y`n{`n  void M() { }`n}`n", $utf8)
    Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
    [void](G @('add', '--', 'x=/y.cs'))
    $env7d = $fakeEnv.Clone(); $env7d['FAKE_DOTNET_EXIT'] = '1'
    $r = G @('commit', '-q', '-m', 'msys name') $env7d
    $args7d = @(); if (Test-Path -LiteralPath $log) { $args7d = @([IO.File]::ReadAllLines($log, $utf8)) }
    Check '7d msys: x=/y.cs arrives as ./x=/y.cs' ($args7d.Count -eq 7 -and $args7d[6] -eq './x=/y.cs') "args=$($args7d -join '|')"
    Check '7d msys: the failed format check blocks the commit' ($r.Code -ne 0 -and $r.Text.Contains('format check failed')) "code=$($r.Code) $($r.Text)"
    [void](G @('rm', '-q', '--cached', '--', 'x=/y.cs'))
    Remove-Item -LiteralPath (Join-Path $tmp 'x=') -Recurse -Force

    # 7e. telemetry opt-out (FORMATHOOK1FIX1 LOW-2): dotnet sees DOTNET_CLI_TELEMETRY_OPTOUT=1 and DOTNET_NOLOGO=1 even when the caller has neither.
    $envLog = Join-Path $fake 'dotnet.env'
    [IO.File]::WriteAllText((Join-Path $tmp 'E.cs'), $okCs, $utf8)
    Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
    [void](G @('add', '--', 'E.cs'))
    $env7e = $fakeEnv.Clone(); $env7e['FAKE_DOTNET_ENVLOG'] = $envLog; $env7e['DOTNET_CLI_TELEMETRY_OPTOUT'] = ''; $env7e['DOTNET_NOLOGO'] = ''
    $r = G @('commit', '-q', '-m', 'telemetry') $env7e
    $envSeen = @(); if (Test-Path -LiteralPath $envLog) { $envSeen = @([IO.File]::ReadAllLines($envLog, $utf8)) }
    Check '7e dotnet runs with DOTNET_CLI_TELEMETRY_OPTOUT=1 and DOTNET_NOLOGO=1' ($r.Code -eq 0 -and ($envSeen -contains 'DOTNET_CLI_TELEMETRY_OPTOUT=1') -and ($envSeen -contains 'DOTNET_NOLOGO=1')) "code=$($r.Code) env=$($envSeen -join '|')"

    # 7f. a top-level name with spaces and non-ASCII (u-umlaut, CJK; built from code points) stays one ./name argument
    $name7f = 'n ' + [char]0xFC + [char]0x4E2D + ' m.cs'
    [IO.File]::WriteAllText((Join-Path $tmp $name7f), $okCs, $utf8)
    Remove-Item -LiteralPath $log -ErrorAction SilentlyContinue
    [void](G @('add', '--', $name7f))
    $r = G @('commit', '-q', '-m', 'spaces and non-ascii') $fakeEnv
    $args7f = @(); if (Test-Path -LiteralPath $log) { $args7f = @([IO.File]::ReadAllLines($log, $utf8)) }
    Check '7f spaces + non-ASCII: one argument ./name' ($r.Code -eq 0 -and $args7f.Count -eq 7 -and $args7f[6] -eq "./$name7f") "code=$($r.Code) args=$($args7f -join '|')"

    # 8. real dotnet: a badly indented .cs blocks the commit; fixing it lets the commit through
    $hasDotnet = $null -ne (Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue)
    Check '8 dotnet is installed (the format check cannot be tested without it)' $hasDotnet
    [IO.File]::WriteAllText((Join-Path $tmp 'Bad.cs'), "class Bad`n{`n  void M() { }`n}`n", $utf8)
    [void](G @('add', '--', 'Bad.cs'))
    $r = G @('commit', '-q', '-m', 'bad format')
    Check '8 badly formatted .cs: commit is blocked with the fix command' ($r.Code -ne 0 -and $r.Text.Contains('pre-commit: format check failed; run: dotnet format whitespace --folder --include ./Bad.cs')) "code=$($r.Code) $($r.Text)"
    [IO.File]::WriteAllText((Join-Path $tmp 'Bad.cs'), "class Bad`n{`n    void M() { }`n}`n", $utf8)
    [void](G @('add', '--', 'Bad.cs'))
    $r = G @('commit', '-q', '-m', 'good format')
    Check '8 after formatting the commit passes' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"

    # 9. fail closed: .cs staged and dotnet not on PATH (gitleaks still reachable)
    $path9 = ShimPath "$tmp-nodotnet" @('git', 'sh', 'gitleaks') 'dotnet'
    [IO.File]::WriteAllText((Join-Path $tmp 'C.cs'), $okCs, $utf8)
    [void](G @('add', '--', 'C.cs'))
    $r = G @('commit', '-q', '-m', 'no dotnet') @{ PATH = $path9 }
    Check '9 dotnet missing with .cs staged: commit is refused (fail closed)' ($r.Code -ne 0 -and $r.Text.Contains('dotnet not found')) "code=$($r.Code) $($r.Text)"
}
finally { Remove-Item -LiteralPath $tmp, "$tmp-shim", "$tmp-fake", "$tmp-nodotnet" -Recurse -Force -ErrorAction SilentlyContinue }
if ($script:fails -gt 0) { Write-Output "FAILED: $($script:fails)"; exit 1 }
Write-Output 'ALL PASS'
