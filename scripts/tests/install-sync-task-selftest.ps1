#Requires -PSEdition Desktop
<#
.SYNOPSIS
  Self-test of scripts/install-sync-task.ps1 (SYNC2). Works ONLY on throwaway directories under %TEMP%: the scheduler operations are replaced
  by a task.json file (RYZHUK_SELFTEST=1 + RYZHUK_SCHEDULER_FAKE_DIR), so the real Task Scheduler is never read or changed.
  Prints PASS/FAIL per case, exit 1 on any FAIL.   -Only <case prefix> runs the cases whose id starts with the prefix (e.g. I2).
#>
param([string]$Only = '')

$ErrorActionPreference = 'Stop'
$installer = Join-Path (Split-Path $PSScriptRoot -Parent) 'install-sync-task.ps1'
$tmpRoot = Join-Path ([IO.Path]::GetTempPath()) ('install-sync-st-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$script:junctions = @()
$utf8 = New-Object Text.UTF8Encoding($false)
$uni = ' ' + [char]0x00FC + [char]0x00EF + [char]0x043F
$taskName = 'RyzhukAssistant-SyncGit'

function Want([string]$id) { return ($Only -eq '' -or $id.StartsWith($Only, [StringComparison]::OrdinalIgnoreCase) -or $Only.StartsWith($id, [StringComparison]::OrdinalIgnoreCase)) }
function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Q([string]$a) {
    if ($a.Length -gt 0 -and $a -notmatch '[\s"]') { return $a }
    $sb = New-Object Text.StringBuilder; [void]$sb.Append('"'); $bs = 0
    foreach ($c in $a.ToCharArray()) {
        if ($c -eq [char]92) { $bs++ }
        elseif ($c -eq [char]34) { [void]$sb.Append('\', $bs * 2 + 1); [void]$sb.Append('"'); $bs = 0 }
        else { if ($bs -gt 0) { [void]$sb.Append('\', $bs); $bs = 0 }; [void]$sb.Append($c) }
    }
    if ($bs -gt 0) { [void]$sb.Append('\', $bs * 2) }
    [void]$sb.Append('"'); return $sb.ToString()
}

# fixture: <root>\repo (fake main checkout: .git directory + scripts\sync-git.ps1) + <root>\sched (fake scheduler directory)
function New-Fix([string]$name, [string]$suffix = '') {
    $root = Join-Path $tmpRoot ($name + $suffix)
    $repo = Join-Path $root 'repo'; $sched = Join-Path $root 'sched'
    New-Item -ItemType Directory -Path (Join-Path $repo '.git'), (Join-Path $repo 'scripts'), $sched, (Join-Path $root 'localapp') -Force | Out-Null
    # the REAL scripts: the pinned copy must verify and run (I5-I7)
    foreach ($n in @('sync-git.ps1', 'scan-range-guard.ps1', 'publish-main-pr.ps1')) { Copy-Item -LiteralPath (Join-Path (Split-Path $PSScriptRoot -Parent) $n) -Destination (Join-Path $repo "scripts\$n") }
    return @{ Root = $root; Repo = $repo; Sched = $sched; Task = (Join-Path $sched 'task.json') }
}
function Run($fx, [string[]]$a, [string]$script = $installer, [hashtable]$envx = @{}) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = (Get-Command powershell -CommandType Application | Select-Object -First 1).Source
    $psi.Arguments = (@('-NoProfile', '-File', $script) + $a | ForEach-Object { Q ([string]$_) }) -join ' '
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.RedirectStandardInput = $true
    $psi.StandardOutputEncoding = $utf8; $psi.StandardErrorEncoding = $utf8
    $psi.WorkingDirectory = $fx.Root
    $psi.EnvironmentVariables['RYZHUK_SELFTEST'] = '1'
    $psi.EnvironmentVariables['LOCALAPPDATA'] = (Join-Path $fx.Root 'localapp')   # the pinned copy goes to the throwaway dir, never to the real profile
    $psi.EnvironmentVariables['RYZHUK_SCHEDULER_FAKE_DIR'] = $fx.Sched
    foreach ($k in $envx.Keys) { $psi.EnvironmentVariables[$k] = [string]$envx[$k] }
    $p = [Diagnostics.Process]::Start($psi)
    $to = $p.StandardOutput.ReadToEndAsync(); $te = $p.StandardError.ReadToEndAsync(); $p.StandardInput.Close()
    if (-not $p.WaitForExit(120000)) { try { $p.Kill() } catch { }; return [pscustomobject]@{ Code = -99; Text = 'TIMEOUT of the test harness' } }
    [void]$to.Wait(5000); [void]$te.Wait(5000)
    $txt = ''
    if ($to.IsCompleted) { $txt += $to.Result }
    if ($te.IsCompleted) { $txt += $te.Result }
    return [pscustomobject]@{ Code = $p.ExitCode; Text = $txt }
}
function Inst($fx, [string[]]$extra = @()) { return (Run $fx (@('-Repo', $fx.Repo) + $extra)) }
function Task($fx) { if (Test-Path -LiteralPath $fx.Task -PathType Leaf) { return ([IO.File]::ReadAllText($fx.Task, $utf8) | ConvertFrom-Json) } else { return $null } }
function FileHash([string]$f) { return (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLowerInvariant() }
# where the pinned copy of THIS fixture's current sync-git.ps1 lives
function PinDir($fx) { return (Join-Path $fx.Root ('localapp\RyzhukAssistantSync\' + (FileHash (Join-Path $fx.Repo 'scripts\sync-git.ps1')).Substring(0, 12))) }
function Expect($fx) { return ('-NoProfile -WindowStyle Hidden -File "' + (PinDir $fx) + '\sync-git.ps1" -Repo "' + $fx.Repo + '" -Auto -Pinned') }
function Hash($fx) { if (Test-Path -LiteralPath $fx.Task -PathType Leaf) { return (Get-FileHash -LiteralPath $fx.Task -Algorithm SHA256).Hash } else { return 'absent' } }

try {
    New-Item -ItemType Directory -Path $tmpRoot -Force | Out-Null
    if (-not (Test-Path -LiteralPath $installer -PathType Leaf)) { Write-Output 'NOTE scripts/install-sync-task.ps1 does not exist yet' }

    # ---------------------------------------------------------------- I1 -WhatIf prints the exact definition, registers nothing
    if (Want 'I1') {
        $fx = New-Fix 'i1'
        $r = Inst $fx @('-WhatIf')
        $expect = Expect $fx
        Check 'I1 -WhatIf: exit 0, prints the exact command and the 15-minute default, registers nothing' ($r.Code -eq 0 -and $r.Text.Contains($expect) -and $r.Text -match 'every 15 minutes' -and $r.Text -match 'would create' -and -not (Test-Path -LiteralPath $fx.Task) -and -not (Test-Path -LiteralPath (Join-Path $fx.Root 'localapp\RyzhukAssistantSync'))) "code=$($r.Code) $($r.Text)"
        Check 'I1 -WhatIf states: only while logged on, no elevation, no stored credentials' ($r.Text -match 'only while the user is logged on' -and $r.Text -match 'no elevation' -and $r.Text -match 'no stored credentials')
        $r = Inst $fx @('-WhatIf', '-IntervalMinutes', '5')
        Check 'I1 -WhatIf with the lower bound 5' ($r.Code -eq 0 -and $r.Text -match 'every 5 minutes') "code=$($r.Code) $($r.Text)"
        $r = Inst $fx @('-WhatIf', '-IntervalMinutes', '240')
        Check 'I1 -WhatIf with the upper bound 240' ($r.Code -eq 0 -and $r.Text -match 'every 240 minutes' -and -not (Test-Path -LiteralPath $fx.Task)) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- I1b install, idempotent re-run, update, WhatIf on an existing task
    if (Want 'I1b') {
        $fx = New-Fix 'i1b'
        $r = Inst $fx @('-IntervalMinutes', '15')
        $t = Task $fx
        $expect = Expect $fx
        Check 'I1b install: task name, command line, working directory and interval registered' ($r.Code -eq 0 -and $null -ne $t -and $t.Name -ceq $taskName -and $t.Arguments -ceq $expect -and $t.IntervalMinutes -eq 15 -and $t.WorkingDirectory -ieq $fx.Repo -and $t.Execute -match 'powershell\.exe\z') "code=$($r.Code) $($r.Text)"
        $h = Hash $fx
        $r = Inst $fx
        Check 'I1b re-run with the same definition is idempotent: exit 0, file untouched' ($r.Code -eq 0 -and $r.Text -match 'already installed' -and (Hash $fx) -ceq $h) "code=$($r.Code) $($r.Text)"
        $r = Inst $fx @('-IntervalMinutes', '30')
        Check 'I1b a different interval updates the same task' ($r.Code -eq 0 -and (Task $fx).IntervalMinutes -eq 30 -and $r.Text -match 'updated') "code=$($r.Code) $($r.Text)"
        $h = Hash $fx
        $r = Inst $fx @('-WhatIf', '-IntervalMinutes', '60')
        Check 'I1b -WhatIf on an existing task prints "would update" and changes nothing' ($r.Code -eq 0 -and $r.Text -match 'would update' -and (Hash $fx) -ceq $h) "code=$($r.Code) $($r.Text)"
        $t = Get-Content -LiteralPath $fx.Task -Raw
        Check 'I1b the registered definition holds no credential and no environment secret' ($t -notmatch '(?i)password|token|secret')
    }

    # ---------------------------------------------------------------- I1c production default invocation (copy in a fake checkout, no -Repo, no -IntervalMinutes)
    if (Want 'I1c') {
        $fx = New-Fix 'i1c'
        $copy = Join-Path $fx.Repo 'scripts\install-sync-task.ps1'
        Copy-Item -LiteralPath $installer -Destination $copy
        $r = Run $fx @() $copy @{ GITHUB_TOKEN = 'ghp_I1CSECRET0123456789abcdef0123456789' }
        $t = Task $fx
        Check 'I1c default invocation (no arguments): registers for the checkout that holds the script, every 15 minutes, -Auto' ($r.Code -eq 0 -and $null -ne $t -and $t.WorkingDirectory -ieq $fx.Repo -and $t.IntervalMinutes -eq 15 -and $t.Arguments -match ' -Auto -Pinned\z') "code=$($r.Code) $($r.Text)"
        Check 'I1c the environment secret never reaches the output or the task' ($r.Text -notmatch 'I1CSECRET' -and (Get-Content -LiteralPath $fx.Task -Raw) -notmatch 'I1CSECRET')
    }

    # ---------------------------------------------------------------- I1d non-ASCII + space path
    if (Want 'I1d') {
        $fx = New-Fix 'i1d' $uni
        $r = Inst $fx
        $t = Task $fx
        Check 'I1d non-ASCII + space repo path: installs, the quoted path is in the command line' ($r.Code -eq 0 -and $null -ne $t -and $t.Arguments.Contains('-File "' + (PinDir $fx) + '\sync-git.ps1"') -and $t.Arguments.Contains('-Repo "' + $fx.Repo + '"')) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- I2 interval range and shape
    if (Want 'I2') {
        $fx = New-Fix 'i2'
        foreach ($v in @('4', '241', '0', '15.5', 'abc', '', '99999', '1e2', ' 15', '15 ')) {
            $r = Inst $fx @('-IntervalMinutes', $v)
            Check ("I2 -IntervalMinutes '" + $v + "' exits 2, nothing registered") ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $fx.Task)) "code=$($r.Code) $($r.Text)"
            $r = Inst $fx @('-WhatIf', '-IntervalMinutes', $v)
            Check ("I2 -WhatIf with -IntervalMinutes '" + $v + "' exits 2 too") ($r.Code -eq 2) "code=$($r.Code)"
        }
    }

    # ---------------------------------------------------------------- I3 -Uninstall
    if (Want 'I3') {
        $fx = New-Fix 'i3'
        [IO.File]::WriteAllText((Join-Path $fx.Sched 'other.json'), '{"Name":"Other"}', $utf8)
        $r = Run $fx @('-Uninstall')
        Check 'I3 -Uninstall when absent: exit 0 with a NOTE' ($r.Code -eq 0 -and $r.Text -match '(?m)^NOTE ') "code=$($r.Code) $($r.Text)"
        $r = Run $fx @('-Uninstall', '-WhatIf')
        Check 'I3 -Uninstall -WhatIf when absent: exit 0 with a NOTE' ($r.Code -eq 0 -and $r.Text -match '(?m)^NOTE ') "code=$($r.Code) $($r.Text)"
        [void](Inst $fx)
        Check 'I3 setup: the task exists' (Test-Path -LiteralPath $fx.Task)
        $h = Hash $fx
        $r = Run $fx @('-Uninstall', '-WhatIf')
        Check 'I3 -Uninstall -WhatIf removes nothing' ($r.Code -eq 0 -and $r.Text -match 'would remove' -and (Hash $fx) -ceq $h) "code=$($r.Code) $($r.Text)"
        $r = Run $fx @('-Uninstall')
        Check 'I3 -Uninstall removes only the SyncGit task (the other entry stays), exit 0' ($r.Code -eq 0 -and -not (Test-Path -LiteralPath $fx.Task) -and (Test-Path -LiteralPath (Join-Path $fx.Sched 'other.json'))) "code=$($r.Code) $($r.Text)"
        $r = Run $fx @('-Uninstall')
        Check 'I3 replay -Uninstall: exit 0 with a NOTE' ($r.Code -eq 0 -and $r.Text -match '(?m)^NOTE ') "code=$($r.Code) $($r.Text)"
        # -Uninstall does not need (or look at) -Repo
        $r = Run $fx @('-Uninstall', '-Repo', 'C:\does\not\exist')
        Check 'I3 -Uninstall ignores -Repo (nothing to validate)' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- I4 hostile arguments and a failing scheduler
    if (Want 'I4') {
        $fx = New-Fix 'i4'
        $r = Inst $fx @('extra')
        Check 'I4 extra positional argument exits 2' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $fx.Task)) "code=$($r.Code) $($r.Text)"
        $r = Run $fx @('-Repo', $fx.Repo, '-Uninstall', '-Uninstall')
        Check 'I4 duplicate -Uninstall is rejected' ($r.Code -ne 0) "code=$($r.Code)"
        $r = Run $fx @('-Repo', $fx.Repo, '-Repo', $fx.Repo)
        Check 'I4 duplicate -Repo is rejected, nothing registered' ($r.Code -ne 0 -and -not (Test-Path -LiteralPath $fx.Task)) "code=$($r.Code)"
        $bad = [ordered]@{
            'relative path'            = 'repo'
            'UNC path'                 = '\\localhost\c$\x'
            'device prefix'            = '\\?\C:\x'
            'dot-dot segment'          = ($fx.Repo + '\..\repo')
            'quote smuggling'          = ($fx.Repo + '" -Evil "')
            'control character'        = ($fx.Repo + [char]1 + 'x')
            'wildcard'                 = ($fx.Root + '\r*')
            'NTFS stream'              = ($fx.Repo + '::$INDEX_ALLOCATION')
            '8.3 short name'           = ($fx.Root + '\REPO~1')
            'reserved device name'     = ($fx.Root + '\NUL')
            'very long path'           = ('C:\' + ('a' * 300))
            'drive root'               = 'C:\'
            'missing directory'        = ($fx.Root + '\nope')
        }
        foreach ($k in $bad.Keys) {
            $r = Run $fx @('-Repo', $bad[$k])
            Check "I4 hostile -Repo ($k) exits 2, nothing registered" ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $fx.Task)) "code=$($r.Code) $($r.Text)"
        }
        # a linked worktree has a .git FILE: sync-git.ps1 would refuse it on every run, so the installer refuses first
        $fw = New-Fix 'i4w'
        Remove-Item -LiteralPath (Join-Path $fw.Repo '.git') -Recurse -Force
        [IO.File]::WriteAllText((Join-Path $fw.Repo '.git'), "gitdir: C:/elsewhere/.git/worktrees/x`n", $utf8)
        $r = Inst $fw
        Check 'I4 a linked worktree (.git file) exits 2' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $fw.Task)) "code=$($r.Code) $($r.Text)"
        $fm = New-Fix 'i4m'
        Remove-Item -LiteralPath (Join-Path $fm.Repo 'scripts\sync-git.ps1') -Force
        $r = Inst $fm
        Check 'I4 a checkout without scripts\sync-git.ps1 exits 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
        $fg = New-Fix 'i4g'
        Remove-Item -LiteralPath (Join-Path $fg.Repo 'scripts\scan-range-guard.ps1') -Force
        $r = Inst $fg
        Check 'I4 a checkout without the helper scripts\scan-range-guard.ps1 exits 2, nothing pinned or registered' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $fg.Task) -and -not (Test-Path -LiteralPath (Join-Path $fg.Root 'localapp\RyzhukAssistantSync'))) "code=$($r.Code) $($r.Text)"
        $fp = New-Fix 'i4p'
        Remove-Item -LiteralPath (Join-Path $fp.Repo 'scripts\publish-main-pr.ps1') -Force
        $r = Inst $fp
        Check 'I4 a checkout without scripts\publish-main-pr.ps1 (SYNC3 helper) exits 2, nothing pinned or registered' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $fp.Task) -and -not (Test-Path -LiteralPath (Join-Path $fp.Root 'localapp\RyzhukAssistantSync'))) "code=$($r.Code) $($r.Text)"
        $fl = New-Fix 'i4l'
        $r = Run $fl @('-Repo', $fl.Repo) $installer @{ LOCALAPPDATA = ($fl.Repo + '\appdata') }
        Check 'I4 a pinned folder inside the repository is refused (a pull could rewrite it), exit 2' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $fl.Task)) "code=$($r.Code) $($r.Text)"
        $r = Run $fl @('-Repo', $fl.Repo) $installer @{ LOCALAPPDATA = 'appdata' }
        Check 'I4 a relative LOCALAPPDATA exits 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
        # a junction anywhere on the path
        $fj = New-Fix 'i4j'
        $junc = Join-Path $fj.Root 'link'
        $mk = & cmd.exe /c mklink /J ('"' + $junc + '"') ('"' + $fj.Repo + '"') 2>&1
        if (Test-Path -LiteralPath $junc) {
            $script:junctions += $junc
            $r = Inst @{ Root = $fj.Root; Sched = $fj.Sched; Repo = $junc; Task = $fj.Task }
            Check 'I4 a -Repo reached through a junction exits 2' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath $fj.Task)) "code=$($r.Code) $($r.Text)"
        }
        else { Check 'I4 junction setup' $false "mklink failed: $mk" }
        # the scheduler refuses: exit 1, no half-written task
        $ff = New-Fix 'i4f'
        [IO.File]::WriteAllText((Join-Path $ff.Sched 'fail.txt'), 'x', $utf8)
        $r = Inst $ff
        Check 'I4 the scheduler refuses the registration: exit 1 with an ERROR line, nothing registered' ($r.Code -eq 1 -and $r.Text -match '(?m)^ERROR ' -and -not (Test-Path -LiteralPath $ff.Task)) "code=$($r.Code) $($r.Text)"
        [void](Inst $fx)
        [IO.File]::WriteAllText((Join-Path $fx.Sched 'fail.txt'), 'x', $utf8)
        $r = Run $fx @('-Uninstall')
        Check 'I4 the scheduler refuses the removal: exit 1, the task is still there' ($r.Code -eq 1 -and (Test-Path -LiteralPath $fx.Task)) "code=$($r.Code) $($r.Text)"
        # the seam directory must exist (an unusable seam is an error, never a fall-through to the real scheduler)
        $r = Run $fx @('-WhatIf', '-Repo', $fx.Repo) $installer @{ RYZHUK_SCHEDULER_FAKE_DIR = ($fx.Root + '\no-such-dir') }
        Check 'I4 a seam directory that does not exist exits 2 (never falls back to the real scheduler)' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- I5 pinned copy + manifest, the task points to it
    if (Want 'I5') {
        $fx = New-Fix 'i5'
        $r = Inst $fx @('-WhatIf')
        $pd = PinDir $fx
        Check 'I5 -WhatIf shows source, destination and sha256 of the three files and the manifest path, and creates nothing' ($r.Code -eq 0 -and $r.Text.Contains('pin ' + (Join-Path $fx.Repo 'scripts\sync-git.ps1') + ' -> ' + $pd + '\sync-git.ps1 sha256 ' + (FileHash (Join-Path $fx.Repo 'scripts\sync-git.ps1'))) -and $r.Text.Contains($pd + '\scan-range-guard.ps1 sha256 ' + (FileHash (Join-Path $fx.Repo 'scripts\scan-range-guard.ps1'))) -and $r.Text.Contains($pd + '\publish-main-pr.ps1 sha256 ' + (FileHash (Join-Path $fx.Repo 'scripts\publish-main-pr.ps1'))) -and $r.Text.Contains($pd + '\pinned-manifest.json') -and -not (Test-Path -LiteralPath (Join-Path $fx.Root 'localapp\RyzhukAssistantSync'))) "code=$($r.Code) $($r.Text)"
        $r = Inst $fx
        $t = Task $fx
        $man = $null
        try { $man = [IO.File]::ReadAllText((Join-Path $pd 'pinned-manifest.json'), $utf8) | ConvertFrom-Json } catch { }
        Check 'I5 install: pinned folder named by the first 12 hex of sha256(sync-git.ps1), all three files copied byte for byte' ($r.Code -eq 0 -and (FileHash (Join-Path $pd 'publish-main-pr.ps1')) -ceq (FileHash (Join-Path $fx.Repo 'scripts\publish-main-pr.ps1')) -and (FileHash (Join-Path $pd 'sync-git.ps1')) -ceq (FileHash (Join-Path $fx.Repo 'scripts\sync-git.ps1')) -and (FileHash (Join-Path $pd 'scan-range-guard.ps1')) -ceq (FileHash (Join-Path $fx.Repo 'scripts\scan-range-guard.ps1'))) "code=$($r.Code) $($r.Text)"
        Check 'I5 manifest holds exactly the three SHA-256 values' ($null -ne $man -and @($man.files.PSObject.Properties).Count -eq 3 -and $man.files.'publish-main-pr.ps1' -ceq (FileHash (Join-Path $pd 'publish-main-pr.ps1')) -and $man.files.'sync-git.ps1' -ceq (FileHash (Join-Path $pd 'sync-git.ps1')) -and $man.files.'scan-range-guard.ps1' -ceq (FileHash (Join-Path $pd 'scan-range-guard.ps1')))
        Check 'I5 the registered task runs the PINNED copy with -Repo <repo> -Auto -Pinned, not the repo script' ($null -ne $t -and $t.Arguments -ceq (Expect $fx) -and -not $t.Arguments.Contains($fx.Repo + '\scripts\sync-git.ps1'))
        $r = Run $fx @('-Pinned', '-Repo', $fx.Repo, '-Auto') ($pd + '\sync-git.ps1')
        Check 'I5 the untouched pinned copy passes its own verification (it fails later, the fake .git is empty, but not with "pinned copy modified")' ($r.Text -notmatch 'pinned copy modified' -and $r.Text -match 'not a git working tree') "code=$($r.Code) $($r.Text)"
        $h = Hash $fx
        $r = Inst $fx
        Check 'I5 re-running the installer is idempotent (pinned folder and task unchanged), exit 0' ($r.Code -eq 0 -and (Hash $fx) -ceq $h -and (FileHash (Join-Path $pd 'sync-git.ps1')) -ceq (FileHash (Join-Path $fx.Repo 'scripts\sync-git.ps1'))) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- I6 a tampered pinned copy stops (exit 2) before anything runs
    if (Want 'I6') {
        $cases = [ordered]@{
            'helper scan-range-guard.ps1 changed (payload appended)' = { param($pd, $mk) Add-Content -LiteralPath (Join-Path $pd 'scan-range-guard.ps1') -Value ("`n[IO.File]::WriteAllText('" + $mk + "', 'ran')") -Encoding UTF8 }
            'publish-main-pr.ps1 changed (payload appended)'         = { param($pd, $mk) Add-Content -LiteralPath (Join-Path $pd 'publish-main-pr.ps1') -Value ("`n[IO.File]::WriteAllText('" + $mk + "', 'ran')") -Encoding UTF8 }
            'publish-main-pr.ps1 deleted'                            = { param($pd, $mk) Remove-Item -LiteralPath (Join-Path $pd 'publish-main-pr.ps1') -Force }
            'publish-main-pr.ps1 replaced by a BOM + CRLF rewrite'   = { param($pd, $mk) $f = Join-Path $pd 'publish-main-pr.ps1'; [IO.File]::WriteAllText($f, ([IO.File]::ReadAllText($f, $utf8) -replace "`n", "`r`n"), (New-Object Text.UTF8Encoding($true))) }
            'manifest misses publish-main-pr.ps1 (two entries)'      = { param($pd, $mk) $f = Join-Path $pd 'pinned-manifest.json'; $m = [IO.File]::ReadAllText($f, $utf8) | ConvertFrom-Json; [IO.File]::WriteAllText($f, ('{"version":1,"files":{"sync-git.ps1":"' + $m.files.'sync-git.ps1' + '","scan-range-guard.ps1":"' + $m.files.'scan-range-guard.ps1' + '"}}'), $utf8) }
            'sync-git.ps1 itself changed'                            = { param($pd, $mk) Add-Content -LiteralPath (Join-Path $pd 'sync-git.ps1') -Value "`n# edited" -Encoding UTF8 }
            'manifest hash altered'                                  = { param($pd, $mk) $f = Join-Path $pd 'pinned-manifest.json'; [IO.File]::WriteAllText($f, ([IO.File]::ReadAllText($f, $utf8) -replace '"scan-range-guard.ps1":"[0-9a-f]', '"scan-range-guard.ps1":"z'), $utf8) }
            'manifest deleted'                                       = { param($pd, $mk) Remove-Item -LiteralPath (Join-Path $pd 'pinned-manifest.json') -Force }
            'manifest lists an extra file'                           = { param($pd, $mk) [IO.File]::WriteAllText((Join-Path $pd 'pinned-manifest.json'), '{"version":1,"files":{"sync-git.ps1":"0","scan-range-guard.ps1":"0","evil.ps1":"0"}}', $utf8) }
            'manifest misses the helper'                             = { param($pd, $mk) $f = Join-Path $pd 'pinned-manifest.json'; $m = [IO.File]::ReadAllText($f, $utf8) | ConvertFrom-Json; [IO.File]::WriteAllText($f, ('{"version":1,"files":{"sync-git.ps1":"' + $m.files.'sync-git.ps1' + '"}}'), $utf8) }
            'manifest is not JSON'                                   = { param($pd, $mk) [IO.File]::WriteAllText((Join-Path $pd 'pinned-manifest.json'), '{ not json', $utf8) }
            'manifest holds a NUL byte'                              = { param($pd, $mk) [IO.File]::WriteAllBytes((Join-Path $pd 'pinned-manifest.json'), [byte[]](123, 0, 125)) }
            'manifest is oversize'                                   = { param($pd, $mk) [IO.File]::WriteAllText((Join-Path $pd 'pinned-manifest.json'), ('{"version":1,"pad":"' + ('a' * 70000) + '"}'), $utf8) }
            'manifest is empty'                                      = { param($pd, $mk) [IO.File]::WriteAllBytes((Join-Path $pd 'pinned-manifest.json'), [byte[]]@()) }
            'helper replaced by a BOM + CRLF rewrite'                = { param($pd, $mk) $f = Join-Path $pd 'scan-range-guard.ps1'; [IO.File]::WriteAllText($f, ([IO.File]::ReadAllText($f, $utf8) -replace "`n", "`r`n"), (New-Object Text.UTF8Encoding($true))) }
        }
        $i = 0
        foreach ($k in $cases.Keys) {
            $i++
            $fx = New-Fix ("i6-$i")
            [void](Inst $fx)
            $pd = PinDir $fx
            $mk = Join-Path $fx.Root 'payload-ran.txt'
            & $cases[$k] $pd $mk
            $r = Run $fx @('-Pinned', '-Repo', $fx.Repo, '-Auto') ($pd + '\sync-git.ps1')
            Check ("I6 tampered pinned copy ($k): STOP pinned copy modified, exit 2, payload never ran") ($r.Code -eq 2 -and $r.Text -match 'STOP 2 pinned copy modified' -and -not (Test-Path -LiteralPath $mk)) "code=$($r.Code) $($r.Text)"
        }
        # the folder name must be the hash of sync-git.ps1: a renamed copy of an otherwise consistent folder is refused
        $fx = New-Fix 'i6r'
        [void](Inst $fx)
        $pd = PinDir $fx
        $moved = Join-Path (Split-Path $pd -Parent) 'aaaaaaaaaaaa'
        Copy-Item -LiteralPath $pd -Destination $moved -Recurse
        $r = Run $fx @('-Pinned', '-Repo', $fx.Repo, '-Auto') ($moved + '\sync-git.ps1')
        Check 'I6 a consistent copy under a wrong folder name is refused, exit 2' ($r.Code -eq 2 -and $r.Text -match 'STOP 2 pinned copy modified') "code=$($r.Code) $($r.Text)"
        $r = Run $fx @('-Pinned', '-Auto') ($pd + '\sync-git.ps1')
        Check 'I6 -Pinned without -Repo exits 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
        # the unpinned production script ignores the pin entirely (no -Pinned, no manifest needed)
        $r = Run $fx @('-Repo', $fx.Repo) (Join-Path $fx.Repo 'scripts\sync-git.ps1')
        Check 'I6 without -Pinned the check is not applied (normal behaviour kept)' ($r.Text -notmatch 'pinned copy modified') "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- I7 changing the repo scripts after install does not change what the task runs
    if (Want 'I7') {
        $fx = New-Fix 'i7'
        [void](Inst $fx)
        $pd = PinDir $fx
        $t0 = Task $fx
        $hTask = Hash $fx
        $hPin = FileHash (Join-Path $pd 'sync-git.ps1'); $hGuard = FileHash (Join-Path $pd 'scan-range-guard.ps1'); $hPub = FileHash (Join-Path $pd 'publish-main-pr.ps1')
        $mk = Join-Path $fx.Root 'repo-code-ran.txt'
        Add-Content -LiteralPath (Join-Path $fx.Repo 'scripts\sync-git.ps1') -Value ("`n[IO.File]::WriteAllText('" + $mk + "', 'ran')") -Encoding UTF8
        Add-Content -LiteralPath (Join-Path $fx.Repo 'scripts\scan-range-guard.ps1') -Value ("`n[IO.File]::WriteAllText('" + $mk + "', 'ran')") -Encoding UTF8
        Add-Content -LiteralPath (Join-Path $fx.Repo 'scripts\publish-main-pr.ps1') -Value ("`n[IO.File]::WriteAllText('" + $mk + "', 'ran')") -Encoding UTF8
        Check 'I7 the registered task and the pinned files are unchanged after the repo scripts changed' ((Hash $fx) -ceq $hTask -and (FileHash (Join-Path $pd 'sync-git.ps1')) -ceq $hPin -and (FileHash (Join-Path $pd 'scan-range-guard.ps1')) -ceq $hGuard -and (FileHash (Join-Path $pd 'publish-main-pr.ps1')) -ceq $hPub)
        $r = Run $fx @('-Pinned', '-Repo', $fx.Repo, '-Auto') ($t0.Arguments -replace '\A.*-File "([^"]+)".*\z', '$1')
        Check 'I7 running exactly what the task runs verifies fine and never executes the changed repo code' ($r.Text -notmatch 'pinned copy modified' -and -not (Test-Path -LiteralPath $mk)) "code=$($r.Code) $($r.Text)"
        $r = Inst $fx @('-WhatIf')
        Check 'I7 -WhatIf now reports an update to a new pinned folder (the owner decides)' ($r.Code -eq 0 -and $r.Text -match 'would update' -and $r.Text.Contains((PinDir $fx)) -and (PinDir $fx) -cne $pd) "code=$($r.Code) $($r.Text)"
        $r = Inst $fx
        Check 'I7 re-running the installer (owner action) is the only way to update: new pinned folder, task re-pointed, old folder left' ($r.Code -eq 0 -and (Task $fx).Arguments -ceq (Expect $fx) -and (Test-Path -LiteralPath $pd) -and (Test-Path -LiteralPath (PinDir $fx))) "code=$($r.Code) $($r.Text)"
    }
}
finally {
    foreach ($j in $script:junctions) { try { if (Test-Path -LiteralPath $j) { [IO.Directory]::Delete($j, $false) } } catch { } }
    try {
        Get-ChildItem -LiteralPath $tmpRoot -Recurse -Force -File -ErrorAction SilentlyContinue | ForEach-Object { try { $_.IsReadOnly = $false } catch { } }
        Remove-Item -LiteralPath $tmpRoot -Recurse -Force -ErrorAction SilentlyContinue
    } catch { }
}

if ($script:fails -gt 0) { Write-Output "FAILED: $script:fails case(s)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
