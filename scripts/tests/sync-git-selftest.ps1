<#
.SYNOPSIS
  Self-test of scripts/sync-git.ps1 (F7): the main == origin/main aligner. Works ONLY on throwaway repos under %TEMP%
  (a local bare repo is the origin; the child gets a fake USERPROFILE, so the real home, STATO.json and repo are never touched).
  Prints PASS/FAIL per case, exit 1 on any FAIL.   -Only <case prefix> runs the cases whose id starts with the prefix (e.g. S4).
#>
param([string]$Only = '')

$ErrorActionPreference = 'Stop'
$sync = Join-Path (Split-Path $PSScriptRoot -Parent) 'sync-git.ps1'
$tmpRoot = Join-Path ([IO.Path]::GetTempPath()) ('sync-git-st-' + [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:fails = 0
$script:junctions = @()
$utf8 = New-Object Text.UTF8Encoding($false)
$env:GIT_AUTHOR_NAME = 'T'; $env:GIT_AUTHOR_EMAIL = 't@example.invalid'
$env:GIT_COMMITTER_NAME = 'T'; $env:GIT_COMMITTER_EMAIL = 't@example.invalid'
$env:GIT_TERMINAL_PROMPT = '0'
$uni = ' ' + [char]0x00FC + [char]0x00EF + [char]0x043F   # space + u-umlaut + i-umlaut + cyrillic pe

function Want([string]$id) { return ($Only -eq "" -or $id.StartsWith($Only, [StringComparison]::OrdinalIgnoreCase) -or $Only.StartsWith($id, [StringComparison]::OrdinalIgnoreCase)) }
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
function G([string]$dir, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& git -C $dir @a 2>&1 | ForEach-Object { "$_" }); $script:gx = $LASTEXITCODE } finally { $ErrorActionPreference = $p }
    return $o
}
function Sha([string]$dir, [string]$rev) { return ((G $dir @('rev-parse', '--verify', $rev)) | Select-Object -First 1) }
# git update-ref --stdin with real stdin (one transaction); returns stderr text
function UpdateRefs([string]$work, [string[]]$lines) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = (Get-Command git -CommandType Application | Select-Object -First 1).Source
    $psi.Arguments = '-C ' + (Q $work) + ' update-ref --stdin'
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $utf8; $psi.StandardErrorEncoding = $utf8
    # a UTF-8 console codepage makes .NET prepend a BOM to the child's stdin: pin a BOM-less encoding around Start
    $oldIn = $null; try { $oldIn = [Console]::InputEncoding; [Console]::InputEncoding = $utf8 } catch { $oldIn = $null }
    try { $p = [Diagnostics.Process]::Start($psi) } finally { if ($oldIn) { try { [Console]::InputEncoding = $oldIn } catch { } } }
    $te = $p.StandardError.ReadToEndAsync(); $to = $p.StandardOutput.ReadToEndAsync()
    $w = New-Object IO.StreamWriter($p.StandardInput.BaseStream, $utf8)
    # git may exit (and close the pipe) before the write ends: that is a rejected ref, not a harness crash
    try { $w.NewLine = "`n"; foreach ($l in $lines) { $w.WriteLine($l) }; $w.Flush() } catch [IO.IOException] { } finally { try { $w.Close() } catch [IO.IOException] { } }
    [void]$p.WaitForExit(120000); [void]$te.Wait(5000); [void]$to.Wait(5000)
    return ($te.Result + ' exit=' + $p.ExitCode)
}
function Commit([string]$work, [string]$file, [string]$text, [string]$msg = 'c') {
    [IO.File]::WriteAllText((Join-Path $work $file), $text, $utf8)
    [void](G $work @('add', '--', $file)); [void](G $work @('commit', '-q', '-m', $msg))
}

# fixture: <root>\origin.git (bare) + <root>\work (main checkout, main pushed) + <root>\home (fake USERPROFILE) + <root>\stato
function New-Fix([string]$name, [string]$suffix = '') {
    $root = Join-Path $tmpRoot ($name + $suffix)
    New-Item -ItemType Directory -Path $root -Force | Out-Null
    $o = Join-Path $root 'origin.git'; $w = Join-Path $root 'work'
    [void](G $root @('init', '-q', '--bare', '-b', 'main', $o))
    [void](G $root @('init', '-q', '-b', 'main', $w))
    [void](G $w @('config', 'user.name', 'T')); [void](G $w @('config', 'user.email', 't@example.invalid'))
    [void](G $w @('config', 'core.autocrlf', 'false'))
    [void](G $w @('remote', 'add', 'origin', $o))
    Commit $w 'README.md' "hello`n" 'init'
    [void](G $w @('push', '-q', '-u', 'origin', 'main'))
    # SYNC3: the helper needs a GitHub URL in remote.origin.url; insteadOf makes git talk to the local bare repo (the helper reads the RAW url)
    [void](G $w @('remote', 'set-url', 'origin', 'https://github.com/selftest/repo.git'))
    [void](G $w @('config', ('url.' + ($o -replace '\\', '/') + '.insteadOf'), 'https://github.com/selftest/repo.git'))
    $home1 = Join-Path $root 'home'; $st = Join-Path $root 'stato'
    New-Item -ItemType Directory -Path $home1, $st -Force | Out-Null
    [IO.File]::WriteAllText((Join-Path $st 'STATO.json'), '{ "versione": 1, "task": {} }', $utf8)
    return @{ Root = $root; Work = $w; Origin = $o; Home = $home1; Stato = $st; Bundles = (Join-Path $home1 '.claude\tools\sessions\bundles') }
}
function OSha($fx, [string]$ref = 'refs/heads/main') { return (Sha $fx.Origin $ref) }
# SYNC3: -Push publishes through a PR branch: it exists on origin at main's tip (origin/main itself is never pushed)
function Pubd($fx) { $m = Sha $fx.Work 'refs/heads/main'; return ((OSha $fx ('refs/heads/publish/main-' + $m.Substring(0, 12))) -ceq $m) }
# a fake gh (logs its arguments next to itself); returns the directory
function MkFakeGh($fx) {
    $bin = Join-Path $fx.Root 'fakegh'; New-Item -ItemType Directory -Path $bin -Force | Out-Null
    $cmd = @('@echo off', 'echo %* >>"%~dp0gh.log"', 'if "%1"=="auth" exit /b 0', 'if "%1"=="pr" if "%2"=="list" exit /b 0',
        'if "%1"=="pr" if "%2"=="create" (echo https://github.com/selftest/repo/pull/7 & exit /b 0)', 'exit /b 0')
    [IO.File]::WriteAllText((Join-Path $bin 'gh.cmd'), (($cmd -join "`r`n") + "`r`n"), [Text.Encoding]::ASCII)
    return $bin
}
# the real gh (if any) must never be reached by a test: PATH entries holding a gh outside the throwaway root are dropped
function NoGh([string]$path) {
    return ((($path -split ';') | Where-Object { $_ -and ($_.StartsWith($tmpRoot, [StringComparison]::OrdinalIgnoreCase) -or -not ((Test-Path -LiteralPath (Join-Path $_ 'gh.exe') -ErrorAction SilentlyContinue) -or (Test-Path -LiteralPath (Join-Path $_ 'gh.cmd') -ErrorAction SilentlyContinue) -or (Test-Path -LiteralPath (Join-Path $_ 'gh.bat') -ErrorAction SilentlyContinue))) }) -join ';')
}
function OHas($fx, [string]$branch) { [void](G $fx.Origin @('rev-parse', '--verify', '--quiet', "refs/heads/$branch")); return ($script:gx -eq 0) }
function LHas($fx, [string]$branch) { [void](G $fx.Work @('rev-parse', '--verify', '--quiet', "refs/heads/$branch")); return ($script:gx -eq 0) }
# branch at the current main tip, optionally pushed
function MkMerged($fx, [string]$name, [bool]$pushIt = $true) {
    [void](G $fx.Work @('branch', $name, 'main'))
    if ($pushIt) { [void](G $fx.Work @('push', '-q', 'origin', "refs/heads/${name}:refs/heads/$name")) }
}
function MkUnmerged($fx, [string]$name, [bool]$pushIt = $true) {
    [void](G $fx.Work @('checkout', '-q', '-b', $name))
    Commit $fx.Work ("u-" + ($name -replace '[^A-Za-z0-9]', '_') + '.txt') "work $name`n" "wip $name"
    if ($pushIt) { [void](G $fx.Work @('push', '-q', 'origin', "refs/heads/${name}:refs/heads/$name")) }
    [void](G $fx.Work @('checkout', '-q', 'main'))
}
function Set-Stato($fx, [string]$json, [bool]$bom = $false, [string]$nl = "`n") {
    $b = (New-Object Text.UTF8Encoding($bom)).GetBytes(($json -replace "`r?`n", $nl))
    $pre = if ($bom) { [byte[]]@(0xEF, 0xBB, 0xBF) } else { [byte[]]@() }
    [IO.File]::WriteAllBytes((Join-Path $fx.Stato 'STATO.json'), [byte[]]($pre + $b))
}
function Stato-Json([hashtable]$tasks) {
    $parts = @(); foreach ($k in $tasks.Keys) { $v = $tasks[$k]; $parts += ('"{0}": {{ "stato": "{1}", "tentativi": {2} }}' -f $k, $v[0], $v[1]) }
    return ('{ "versione": 1, "task": { ' + ($parts -join ', ') + ' } }')
}

# runs sync-git.ps1 as a child powershell with a scrubbed-by-override environment (fake USERPROFILE); returns Code/Text/Secs
function RunSync($fx, [string[]]$a, [hashtable]$envx = @{}, [string]$raw = '', [int]$timeout = 150, [string]$scriptPath = '') {
    $syncRun = if ($scriptPath) { $scriptPath } else { $sync }
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = (Get-Command powershell -CommandType Application | Select-Object -First 1).Source
    $argText = (@('-NoProfile', '-File', $syncRun) + $a | ForEach-Object { Q ([string]$_) }) -join ' '
    if ($raw) { $argText = ((@('-NoProfile', '-File', $syncRun) | ForEach-Object { Q $_ }) -join ' ') + ' ' + $raw }
    $psi.Arguments = $argText
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
    $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.RedirectStandardInput = $true
    $psi.StandardOutputEncoding = $utf8; $psi.StandardErrorEncoding = $utf8
    $psi.WorkingDirectory = $fx.Root
    $psi.EnvironmentVariables['USERPROFILE'] = $fx.Home
    foreach ($k in $envx.Keys) { if ($null -eq $envx[$k]) { [void]$psi.EnvironmentVariables.Remove($k) } else { $psi.EnvironmentVariables[$k] = [string]$envx[$k] } }
    $psi.EnvironmentVariables['PATH'] = NoGh ([string]$psi.EnvironmentVariables['PATH'])
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $p = [Diagnostics.Process]::Start($psi)
    $to = $p.StandardOutput.ReadToEndAsync(); $te = $p.StandardError.ReadToEndAsync(); $p.StandardInput.Close()
    if (-not $p.WaitForExit($timeout * 1000)) { try { $p.Kill() } catch { }; $sw.Stop(); return [pscustomobject]@{ Code = -99; Text = 'TIMEOUT of the test harness'; Secs = $sw.Elapsed.TotalSeconds } }
    [void]$to.Wait(5000); [void]$te.Wait(5000)
    $sw.Stop()
    $txt = ''
    if ($to.IsCompleted) { $txt += $to.Result }
    if ($te.IsCompleted) { $txt += $te.Result }
    return [pscustomobject]@{ Code = $p.ExitCode; Text = $txt; Secs = $sw.Elapsed.TotalSeconds }
}
function Std($fx, [string[]]$extra = @(), [hashtable]$envx = @{}) { return (RunSync $fx (@('-Repo', $fx.Work, '-StatoDir', $fx.Stato) + $extra) $envx) }
function Lines($r, [string]$prefix) { return ,@($r.Text -split "`r?`n" | Where-Object { $_.StartsWith($prefix, [StringComparison]::Ordinal) }) }
function Snap($fx) {
    $s = @()
    $s += (G $fx.Work @('for-each-ref', '--format=%(refname) %(objectname)'))
    $s += (G $fx.Origin @('for-each-ref', '--format=%(refname) %(objectname)'))
    $s += (G $fx.Work @('status', '--porcelain', '--untracked-files=all'))
    $s += (G $fx.Work @('symbolic-ref', 'HEAD'))
    Get-ChildItem -LiteralPath $fx.Work -Recurse -File -Force | Where-Object { $_.FullName -notlike '*\.git\*' } | Sort-Object FullName | ForEach-Object { $s += ($_.FullName.Substring($fx.Work.Length) + ' ' + (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash) }
    return ($s -join "`n")
}
$syncLine0 = 'SYNC main ahead 0 behind 0 branches-local 0 branches-remote 0 worktrees 0 active 0'

try {
    New-Item -ItemType Directory -Path $tmpRoot -Force | Out-Null
    if (-not (Test-Path -LiteralPath $sync -PathType Leaf)) { Write-Output "NOTE scripts/sync-git.ps1 does not exist yet" }

    # ---------------------------------------------------------------- S1 aligned
    if (Want 'S1') {
        $fx = New-Fix 's1'
        $r = Std $fx
        Check 'S1 aligned main == origin/main, no other branch: SYNC line, exit 0' ($r.Code -eq 0 -and (Lines $r 'SYNC ').Count -eq 1 -and (Lines $r 'SYNC ')[0] -ceq $syncLine0) "code=$($r.Code) $($r.Text)"
        Check 'S1 no STRAY line when aligned' ($r.Code -eq 0 -and (Lines $r 'STRAY ').Count -eq 0)
        $fu = New-Fix 's1u' $uni
        $uStato = Join-Path $fu.Root ('stato' + $uni); New-Item -ItemType Directory -Path $uStato -Force | Out-Null
        $fu.Stato = $uStato; Set-Stato $fu '{ "versione": 1, "task": {} }'
        $r = Std $fu
        Check 'S1u non-ASCII + space repo and stato path: aligned, exit 0' ($r.Code -eq 0 -and $r.Text -match [regex]::Escape($syncLine0)) "code=$($r.Code) $($r.Text)"
        $r = Std $fu @('-Apply')
        Check 'S1u -Apply on an aligned non-ASCII repo changes nothing, exit 0' ($r.Code -eq 0)
    }

    # ---------------------------------------------------------------- S2 ahead / push
    if (Want 'S2') {
        $fx = New-Fix 's2'
        $old = OSha $fx
        Commit $fx.Work 'a.txt' "a`n" 'ahead1'
        $r = Std $fx
        Check 'S2 main ahead of origin: exit 1, ahead 1' ($r.Code -eq 1 -and $r.Text -match 'SYNC main ahead 1 behind 0 ') "code=$($r.Code) $($r.Text)"
        Check 'S2 read-only run pushes nothing' ((OSha $fx) -ceq $old)
        $r = Std $fx @('-Push')
        $new = OSha $fx
        Check 'S2b -Push with clean gitleaks publishes through a PR branch: exit 0, PUBLISHED pr line, publish branch at main, origin main unchanged' ($r.Code -eq 0 -and $r.Text -match '(?m)^PUBLISHED pr main ' -and $r.Text -notmatch '(?m)^PUSHED' -and (Pubd $fx) -and $new -ceq $old -and $r.Text -match 'ahead 1 behind 0') "code=$($r.Code) $($r.Text)"
        $pbr = 'refs/heads/publish/main-' + (Sha $fx.Work 'refs/heads/main').Substring(0, 12)
        [void](G $fx.Origin @('merge-base', '--is-ancestor', $old, (OSha $fx $pbr)))
        Check 'S2b the publish branch is a fast-forward of the old origin tip' ($script:gx -eq 0 -and (OSha $fx $pbr) -cne $old)
        $r = Std $fx @('-Push')
        Check 'S2b replay -Push while the PR is pending: exit 0, branch reused, origin main still unchanged' ($r.Code -eq 0 -and $new -ceq (OSha $fx) -and (Pubd $fx)) "code=$($r.Code) $($r.Text)"
        $r = Std $fx
        Check 'S2d the pending publish branch is not a stray (no STRAY line)' ((Lines $r 'STRAY ').Count -eq 0) $r.Text
        [void](G $fx.Origin @('update-ref', 'refs/heads/main', (OSha $fx $pbr)))   # the PR got merged
        $r = Std $fx
        Check 'S2d merged: the publish branch becomes a merged stray, main is aligned' ($r.Text -match '(?m)^STRAY origin/publish/main-[0-9a-f]{12} merged' -and $r.Text -match 'ahead 0 behind 0') "code=$($r.Code) $($r.Text)"
        $r = Std $fx @('-Apply')
        Check 'S2d -Apply deletes the merged publish branch on origin' ($r.Code -eq 0 -and -not (OHas $fx ($pbr -replace '^refs/heads/', ''))) "code=$($r.Code) $($r.Text)"
        $fg = New-Fix 's2c'
        $oldG = OSha $fg
        Commit $fg.Work 'a.txt' "a`
" 'ahead1'
        $bin = MkFakeGh $fg
        $r = Std $fg @('-Push') @{ PATH = ($bin + ';' + $env:PATH) }
        $ghLog = ''; if (Test-Path -LiteralPath (Join-Path $bin 'gh.log')) { $ghLog = [IO.File]::ReadAllText((Join-Path $bin 'gh.log')) }
        Check 'S2c -Push with a gh on PATH: PR created and auto-merge enabled, never a direct push (origin main unchanged), exit 0' ($r.Code -eq 0 -and $ghLog -match 'pr create' -and $ghLog -match 'pr merge 7 .*--auto' -and $r.Text -match 'auto-merge on' -and (Pubd $fg) -and (OSha $fg) -ceq $oldG) "code=$($r.Code) $($r.Text) $ghLog"
        $fm = New-Fix 's2e'
        $oldM = OSha $fm
        Commit $fm.Work 'a.txt' "a`
" 'ahead1'
        $cp = Join-Path $fm.Root 'scripts-copy'; New-Item -ItemType Directory -Path $cp -Force | Out-Null
        Copy-Item -LiteralPath $sync, (Join-Path (Split-Path $sync -Parent) 'scan-range-guard.ps1') -Destination $cp
        $r = RunSync $fm @('-Repo', $fm.Work, '-StatoDir', $fm.Stato, '-Push') @{} '' 150 (Join-Path $cp 'sync-git.ps1')
        Check 'S2e the publish helper is missing next to the script: fail closed exit 11, nothing pushed' ($r.Code -eq 11 -and (OSha $fm) -ceq $oldM -and @(G $fm.Origin @('for-each-ref', 'refs/heads/publish')).Count -eq 0) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- S3 origin ahead / diverged
    if (Want 'S3') {
        $fx = New-Fix 's3'
        $other = Join-Path $fx.Root 'other'
        [void](G $fx.Root @('clone', '-q', $fx.Origin, $other))
        [void](G $other @('config', 'user.name', 'T')); [void](G $other @('config', 'user.email', 't@x.invalid'))
        Commit $other 'o.txt' "o`n" 'on origin'
        [void](G $other @('push', '-q', 'origin', 'main'))
        $oTip = OSha $fx
        $r = Std $fx @('-Push')
        Check 'S3 origin ahead: -Push refuses, exit 1, behind 1, nothing pushed' ($r.Code -eq 1 -and $r.Text -match 'behind 1' -and (OSha $fx) -ceq $oTip) "code=$($r.Code) $($r.Text)"
        Commit $fx.Work 'l.txt' "l`n" 'local diverge'
        $r = Std $fx @('-Push')
        Check 'S3b diverged: -Push refuses, exit 1, ahead 1 behind 1, origin untouched' ($r.Code -eq 1 -and $r.Text -match 'ahead 1 behind 1' -and (OSha $fx) -ceq $oTip -and $r.Text -match 'REFUSE push') "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- S4 stray merged branches
    if (Want 'S4') {
        $fx = New-Fix 's4'
        MkMerged $fx 'topic/done'
        $r = Std $fx
        $strays = Lines $r 'STRAY '
        Check 'S4 merged stray local+remote: two STRAY lines, exit 1' ($r.Code -eq 1 -and $strays.Count -eq 2 -and ($strays -contains 'STRAY topic/done merged') -and ($strays -contains 'STRAY origin/topic/done merged')) "code=$($r.Code) $($r.Text)"
        Check 'S4 read-only run deletes nothing' ((LHas $fx 'topic/done') -and (OHas $fx 'topic/done'))
        $r = Std $fx @('-Apply')
        Check 'S4 -Apply deletes both local and remote, exit 0' ($r.Code -eq 0 -and -not (LHas $fx 'topic/done') -and -not (OHas $fx 'topic/done') -and $r.Text -match $syncLine0) "code=$($r.Code) $($r.Text)"
        $r = Std $fx @('-Apply')
        Check 'S4 replay -Apply is idempotent, exit 0' ($r.Code -eq 0)

        # S4b active task ids from a fake STATO.json
        $fb = New-Fix 's4b'
        foreach ($b in @('task/ACT1-foo', 'task/RUN2-bar', 'task/FAIL1-x', 'task/FAIL2-x', 'task/DONE1-x', 'claude/ACT1-wip')) { MkMerged $fb $b }
        Set-Stato $fb (Stato-Json @{ 'ACT1' = @('lanciata', 0); 'RUN2' = @('gate', 0); 'FAIL1' = @('fallita', 1); 'FAIL2' = @('fallita', 2); 'DONE1' = @('chiusa', 0) })
        $r = Std $fb
        $s = Lines $r 'STRAY '
        Check 'S4b active ids (lanciata, gate, fallita with retries left) are never stray' ($r.Code -eq 1 -and -not ($s -match 'ACT1|RUN2|FAIL1')) $r.Text
        Check 'S4b chiusa and fallita-without-retries branches are stray; active count 3' (($s -contains 'STRAY task/DONE1-x merged') -and ($s -contains 'STRAY task/FAIL2-x merged') -and $r.Text -match 'active 3') $r.Text
        $r = Std $fb @('-Apply')
        Check 'S4b -Apply keeps every active-task branch (local and remote), deletes the others' ((LHas $fb 'task/ACT1-foo') -and (OHas $fb 'task/ACT1-foo') -and (LHas $fb 'claude/ACT1-wip') -and (LHas $fb 'task/RUN2-bar') -and (LHas $fb 'task/FAIL1-x') -and -not (LHas $fb 'task/DONE1-x') -and -not (OHas $fb 'task/DONE1-x') -and -not (LHas $fb 'task/FAIL2-x') -and $r.Code -eq 0) "code=$($r.Code) $($r.Text)"

        # S4c current branch: the checkout is on a non-main branch -> -Apply refuses, nothing deleted
        $fc = New-Fix 's4c'
        MkMerged $fc 'topic/cur'; MkMerged $fc 'topic/other'
        [void](G $fc.Work @('checkout', '-q', 'topic/cur'))
        $r = Std $fc
        Check 'S4c the current branch is never reported stray' (-not ((Lines $r 'STRAY ') -match 'STRAY topic/cur ')) $r.Text
        $r = Std $fc @('-Apply')
        Check 'S4c -Apply with the checkout off main refuses and deletes nothing, exit 1' ($r.Code -eq 1 -and $r.Text -match 'REFUSE apply' -and (LHas $fc 'topic/cur') -and (LHas $fc 'topic/other') -and (OHas $fc 'topic/other')) "code=$($r.Code) $($r.Text)"

        # S4d checked-out worktree branch kept
        $fd = New-Fix 's4d'
        MkMerged $fd 'topic/gone'
        $wt = Join-Path $fd.Root 'wt'
        [void](G $fd.Work @('worktree', 'add', '-q', $wt, '-b', 'wt/merged', 'main'))
        $r = Std $fd @('-Apply')
        Check 'S4d a branch checked out in a linked worktree is kept, others deleted, worktrees 1' ((LHas $fd 'wt/merged') -and -not (LHas $fd 'topic/gone') -and $r.Text -match 'worktrees 1 ' -and $r.Code -eq 0) "code=$($r.Code) $($r.Text)"
        $r = RunSync $fd @('-Repo', $wt, '-StatoDir', $fd.Stato)
        Check 'S4d -Repo pointing at a linked worktree exits 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- S5 unmerged stray work -> bundle, keep
    if (Want 'S5') {
        $fx = New-Fix 's5'
        MkUnmerged $fx 'topic/work'
        Set-Stato $fx '{ "versione": 1, "task": {} }'
        $tip = Sha $fx.Work 'refs/heads/topic/work'
        $r = Std $fx @('-Apply')
        $bl = Lines $r 'BUNDLED '
        $files = @(); if (Test-Path -LiteralPath $fx.Bundles) { $files = @(Get-ChildItem -LiteralPath $fx.Bundles -File) }
        Check 'S5 unmerged stray: bundle printed, exit 1, branches kept (local and remote)' ($r.Code -eq 1 -and $bl.Count -eq 2 -and (LHas $fx 'topic/work') -and (OHas $fx 'topic/work')) "code=$($r.Code) $($r.Text)"
        Check 'S5 the bundle lives in the user bundles dir (outside the repo, not audits) and verifies' ($files.Count -eq 2 -and ($files[0].FullName -notlike "$($fx.Work)*") -and ($files[0].FullName -notmatch 'audits') -and $(G $fx.Work @('bundle', 'verify', $files[0].FullName) | Out-Null; $script:gx -eq 0)) "files=$($files.Count)"
        Check 'S5 the branch tip is preserved in the bundle' ((@(G $fx.Work @('bundle', 'list-heads', $files[0].FullName)) -join ' ') -match $tip)
        $r = Std $fx @('-Apply')
        $files2 = @(Get-ChildItem -LiteralPath $fx.Bundles -File)
        Check 'S5 replay -Apply: no duplicate bundles, branch still kept, exit 1' ($r.Code -eq 1 -and $files2.Count -eq 2 -and (LHas $fx 'topic/work')) "code=$($r.Code) n=$($files2.Count)"
        $r = Std $fx @('-Apply', '-BundleDir', (Join-Path $fx.Work 'bundles'))
        Check 'S5c -BundleDir inside the repo exits 2, branch kept' ($r.Code -eq 2 -and (LHas $fx 'topic/work') -and -not (Test-Path -LiteralPath (Join-Path $fx.Work 'bundles'))) "code=$($r.Code) $($r.Text)"
        $r = Std $fx @('-Apply', '-BundleDir', (Join-Path $fx.Root 'sessions\audits'))
        Check 'S5d -BundleDir named audits exits 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
        # unmerged work is never deleted even when the merged-looking name matches an active-less id
        Check 'S5e never -D: the unmerged tip is still reachable after all runs' ((Sha $fx.Work 'refs/heads/topic/work') -ceq $tip -and (OSha $fx 'refs/heads/topic/work') -ceq $tip)
    }

    # ---------------------------------------------------------------- S6 gitleaks
    if (Want 'S6') {
        $fx = New-Fix 's6'
        $old = OSha $fx
        $secret = 'ghp_' + (([Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')).Substring(0, 36))
        Commit $fx.Work 'cfg.env' ("GITHUB_TOKEN=`"$secret`"`n") 'oops'
        $r = Std $fx @('-Push')
        Check 'S6 planted secret in the unpushed commit: -Push exits 11, nothing pushed' ($r.Code -eq 11 -and (OSha $fx) -ceq $old) "code=$($r.Code) $($r.Text)"
        Check 'S6 the secret is never printed' ($r.Text -notmatch [regex]::Escape($secret))
        $fb = New-Fix 's6b'
        $old = OSha $fb
        Commit $fb.Work 'ok.txt' "fine`n" 'clean'
        $path = (($env:PATH -split ';') | Where-Object { $_ -and -not (Test-Path -LiteralPath (Join-Path $_ 'gitleaks.exe') -ErrorAction SilentlyContinue) }) -join ';'
        $r = Std $fb @('-Push') @{ PATH = $path }
        Check 'S6b gitleaks missing from PATH: -Push exits 11, nothing pushed' ($r.Code -eq 11 -and (OSha $fb) -ceq $old) "code=$($r.Code) $($r.Text)"
        $r = Std $fb @('-Push', '-Apply') @{ PATH = $path }
        Check 'S6b fail closed before any change (-Apply too)' ($r.Code -eq 11)

        # S6c: the unpushed commit brings BOTH an allowlist config and the secret: the config is read from origin (base), not from the scanned commits
        $allow = "[extend]`nuseDefault = true`n[allowlist]`npaths = ['''cfg\.env''']`nregexes = ['''ghp_[0-9a-f]{36}''']`n"
        $fc = New-Fix 's6c'
        $old = OSha $fc
        $secretC = 'ghp_' + (([Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')).Substring(0, 36))
        [IO.File]::WriteAllText((Join-Path $fc.Work '.gitleaks.toml'), $allow, $utf8)
        [IO.File]::WriteAllText((Join-Path $fc.Work 'cfg.env'), "GITHUB_TOKEN=`"$secretC`"`n", $utf8)
        [void](G $fc.Work @('add', '--', '.gitleaks.toml', 'cfg.env')); [void](G $fc.Work @('commit', '-q', '-m', 'self-registering allowlist'))
        $r = Std $fc @('-Push')
        Check 'S6c a commit that adds its own allowlist + a secret: -Push exits 11, nothing pushed' ($r.Code -eq 11 -and (OSha $fc) -ceq $old) "code=$($r.Code) origin=$(OSha $fc) $($r.Text)"
        Check 'S6c the secret is never printed' ($r.Text -notmatch [regex]::Escape($secretC))
        # the same allowlist already on origin IS honoured (proves the config is really read from origin's tree)
        $fo = New-Fix 's6c2'
        Commit $fo.Work '.gitleaks.toml' $allow 'allowlist'
        [void](G $fo.Work @('push', '-q', 'origin', 'main'))
        $secretO = 'ghp_' + (([Guid]::NewGuid().ToString('N') + [Guid]::NewGuid().ToString('N')).Substring(0, 36))
        Commit $fo.Work 'cfg.env' ("GITHUB_TOKEN=`"$secretO`"`n") 'allowlisted by the published config'
        $new = Sha $fo.Work 'refs/heads/main'
        $r = Std $fo @('-Push')
        Check 'S6c2 an allowlist already published on origin is honoured: -Push exits 0, publish branch == main' ($r.Code -eq 0 -and (Pubd $fo)) "code=$($r.Code) $($r.Text)"

        # S6d: main moves between the scan and the push (a fake gitleaks on PATH commits to main while "scanning")
        $fd = New-Fix 's6d'
        Commit $fd.Work 'ok.txt' "fine`n" 'clean'
        $old = OSha $fd
        $scanned = Sha $fd.Work 'refs/heads/main'
        $bin = Join-Path $fd.Root 'fakebin'; New-Item -ItemType Directory -Path $bin -Force | Out-Null
        $marker = Join-Path $fd.Root 'ran.txt'
        $cmdText = "@echo off`r`necho x> `"$marker`"`r`ngit -C `"$($fd.Work)`" commit --allow-empty -q -m moved-during-scan`r`nexit /b 0`r`n"
        [IO.File]::WriteAllText((Join-Path $bin 'gitleaks.cmd'), $cmdText, (New-Object Text.ASCIIEncoding))
        $r = Std $fd @('-Push') @{ PATH = ($bin + ';' + $env:PATH) }
        Check 'S6d the seam ran (main moved during the scan)' ((Test-Path -LiteralPath $marker) -and (Sha $fd.Work 'refs/heads/main') -cne $scanned) "code=$($r.Code) $($r.Text)"
        Check 'S6d main moved after the scan: -Push refuses, exit 1, nothing pushed' ($r.Code -eq 1 -and $r.Text -match 'REFUSE push' -and (OSha $fd) -ceq $old) "code=$($r.Code) origin=$(OSha $fd) $($r.Text)"

        # S6e: a live close-task lock
        $fe = New-Fix 's6e'
        Commit $fe.Work 'ok.txt' "fine`n" 'clean'
        $old = OSha $fe
        $lockE = Join-Path $fe.Work '.git\ryzhuk-close-task.lock'
        [IO.File]::WriteAllText($lockE, [string]$PID, $utf8)
        $r = Std $fe @('-Push')
        Check 'S6e a live close-task lock: -Push refuses, exit 1, nothing pushed' ($r.Code -eq 1 -and $r.Text -match 'REFUSE push' -and (OSha $fe) -ceq $old) "code=$($r.Code) origin=$(OSha $fe) $($r.Text)"
        Remove-Item -LiteralPath $lockE -Force
        $r = Std $fe @('-Push')
        Check 'S6e lock gone: -Push proceeds, exit 0' ($r.Code -eq 0 -and (Pubd $fe)) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- S7 hostile ref names
    if (Want 'S7') {
        $fx = New-Fix 's7'
        $canary = Join-Path $fx.Root 'canary.txt'
        $tip = Sha $fx.Work 'refs/heads/main'
        $names = @('-dash', ('un' + [char]0x00EF + 'code'), 'semi;colon', 'sub$(x)', 'back`tick', ('l' + ('o' * 150) + 'ng'), 'amp&echo', 'pct%25', "q'uote")
        $created = @()
        foreach ($n in $names) { $e = UpdateRefs $fx.Work @("create refs/heads/$n $tip"); if ($e -match 'exit=0') { $created += $n } }
        [void](G $fx.Work @('push', '-q', 'origin', "refs/heads/semi;colon:refs/heads/semi;colon"))
        $r = Std $fx @('-Apply')
        $s = Lines $r 'STRAY '
        $before = @(G $fx.Work @('for-each-ref', '--format=%(refname)', 'refs/heads')).Count
        Check 'S7 hostile branch names: every one reported STRAY invalid-name, none deleted, exit 1' ($r.Code -eq 1 -and ($s | Where-Object { $_ -match ' invalid-name$' }).Count -ge ($created.Count + 1) -and $created.Count -ge 7 -and $before -ge ($created.Count + 1)) "code=$($r.Code) n=$($s.Count) before=$before $($r.Text)"
        Check 'S7 no hostile name reached a shell (no canary file)' (-not (Test-Path -LiteralPath $canary))
        Check 'S7 remote branch with a hostile name is kept on origin' (OHas $fx 'semi;colon')
        $r = Std $fx @('-Apply', '-Push')
        Check 'S7 replay of -Apply -Push is stable (exit 1, same refs)' ($r.Code -eq 1 -and @(G $fx.Work @('for-each-ref', '--format=%(refname)', 'refs/heads')).Count -eq $before)

        # S7c oversize ref count -> exit 2 (fail closed)
        $fb = New-Fix 's7c'
        $tip = Sha $fb.Work 'refs/heads/main'
        $lines = 1..2100 | ForEach-Object { "create refs/heads/bulk/b$_ $tip" }
        $e = UpdateRefs $fb.Work $lines
        $r = Std $fb @('-Apply')
        Check 'S7c more than 2000 branch refs: exit 2, nothing deleted' ($r.Code -eq 2 -and (LHas $fb 'bulk/b1')) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- S8 hostile -Repo
    if (Want 'S8') {
        $fx = New-Fix 's8'
        MkMerged $fx 'topic/keep'
        $w = $fx.Work
        $drive = $w.Substring(0, 1)
        $unc = '\\localhost\' + $drive + '$' + $w.Substring(2)
        $junc = Join-Path $fx.Root 'junc'
        New-Item -ItemType Junction -Path $junc -Target $w | Out-Null; $script:junctions += $junc
        $short = $w; try { $short = (New-Object -ComObject Scripting.FileSystemObject).GetFolder($w).ShortPath } catch { }
        $file = Join-Path $w 'README.md'
        $cases = [ordered]@{
            'relative'          = '.\work'
            'relative-dotdot'   = ($w + '\..\work')
            'UNC admin share'   = $unc
            'device prefix'     = ('\\?\' + $w)
            'device dot'        = ('\\.\' + $w)
            'forward device'    = ('//?/' + $w)
            '8.3 literal'       = 'C:\PROGRA~1\Git'
            '8.3 real'          = $short
            'junction'          = $junc
            'junction subpath'  = (Join-Path $junc 'sub')
            'subdirectory'      = (New-Item -ItemType Directory -Path (Join-Path $w 'sub') -Force).FullName
            'nonexistent'       = (Join-Path $fx.Root 'nope')
            'a file'            = $file
            'ADS stream'        = ($w + ':stream')
            'ADS index alloc'   = ($w + '::$INDEX_ALLOCATION')
            'device name'       = (Join-Path $fx.Root 'NUL')
            'device name ext'   = (Join-Path $fx.Root 'con.txt')
            'wildcard'          = (Join-Path $fx.Root 'wor*')
            'drive relative'    = ($drive + ':work')
            'very long'         = ('C:\' + ('a' * 5000))
            'origin bare repo'  = $fx.Origin
        }
        foreach ($k in $cases.Keys) {
            if ($k -eq '8.3 real' -and $short -notmatch '~\d') { Check "S8 ${k} (8.3 names disabled on this volume: not applicable)" $true; continue }
            $r = RunSync $fx @('-Repo', $cases[$k], '-StatoDir', $fx.Stato, '-Apply')
            Check "S8 -Repo $k exits 2 and changes nothing" ($r.Code -eq 2 -and (LHas $fx 'topic/keep') -and (OHas $fx 'topic/keep')) "code=$($r.Code) $($r.Text)"
        }
        # trailing backslash quote smuggling: "C:\...\work\" -Apply  (the quote is swallowed by the PS 5.1 -File parser)
        $r = RunSync $fx @() @{} ('-Repo "' + $w + '\" -StatoDir "' + $fx.Stato + '" -Apply')
        Check 'S8 trailing-backslash quote smuggling exits 2 and -Apply never runs' ($r.Code -eq 2 -and (LHas $fx 'topic/keep') -and (OHas $fx 'topic/keep')) "code=$($r.Code) $($r.Text)"
        # a normal trailing backslash passed correctly is fine
        $r = RunSync $fx @('-Repo', ($w + '\'), '-StatoDir', $fx.Stato)
        Check 'S8 a plain trailing backslash is accepted (read-only run, stray reported)' ($r.Code -eq 1 -and $r.Text -match 'STRAY topic/keep merged') "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- S9 STATO.json
    if (Want 'S9') {
        $fx = New-Fix 's9'
        MkMerged $fx 'task/ACT1-foo'
        $sf = Join-Path $fx.Stato 'STATO.json'
        Remove-Item -LiteralPath $sf -Force
        $r = Std $fx
        Check 'S9 -StatoDir given but STATO.json missing: exit 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
        $r = RunSync $fx @('-Repo', $fx.Work)
        Check 'S9 no -StatoDir and no STATO.json in the default dir: no active ids, read-only still works (stray reported, exit 1)' ($r.Code -eq 1 -and $r.Text -match 'STRAY task/ACT1-foo merged' -and $r.Text -match 'active 0') "code=$($r.Code) $($r.Text)"
        $r = RunSync $fx @('-Repo', $fx.Work, '-Apply')
        Check 'S9 -Apply without any STATO.json fails closed (exit 2), branch kept' ($r.Code -eq 2 -and (LHas $fx 'task/ACT1-foo')) "code=$($r.Code) $($r.Text)"
        # default STATO.json under the fake USERPROFILE is read
        $defDir = Join-Path $fx.Home '.claude\tools\sessions'; New-Item -ItemType Directory -Path $defDir -Force | Out-Null
        [IO.File]::WriteAllText((Join-Path $defDir 'STATO.json'), (Stato-Json @{ 'ACT1' = @('implementata', 0) }), $utf8)
        $r = RunSync $fx @('-Repo', $fx.Work, '-Apply')
        Check 'S9 default STATO.json (USERPROFILE\.claude\tools\sessions) is read: active branch kept, exit 0' ($r.Code -eq 0 -and (LHas $fx 'task/ACT1-foo')) "code=$($r.Code) $($r.Text)"

        $bad = [ordered]@{
            'malformed'        = [byte[]][Text.Encoding]::UTF8.GetBytes('{ "task": { "ACT1": { "stato": ')
            'empty file'       = [byte[]]@()
            'NUL byte'         = [byte[]][Text.Encoding]::UTF8.GetBytes("{ `"task`": {} }" + [char]0 + " ")
            'invalid UTF-8'    = [byte[]]@(0x7B, 0x22, 0x74, 0x22, 0x3A, 0xC3, 0x28, 0x7D)
            'task is array'    = [byte[]][Text.Encoding]::UTF8.GetBytes('{ "task": [1,2] }')
            'no task key'      = [byte[]][Text.Encoding]::UTF8.GetBytes('{ "versione": 1 }')
            'bad id key'       = [byte[]][Text.Encoding]::UTF8.GetBytes('{ "task": { "../x;rm": { "stato": "gate" } } }')
            'stato not string' = [byte[]][Text.Encoding]::UTF8.GetBytes('{ "task": { "ACT1": { "stato": 5 } } }')
            'oversize'         = [byte[]][Text.Encoding]::UTF8.GetBytes('{ "task": {}, "pad": "' + ('x' * (3MB)) + '" }')
        }
        foreach ($k in $bad.Keys) {
            [IO.File]::WriteAllBytes($sf, [byte[]]$bad[$k])
            $r = Std $fx @('-Apply')
            Check "S9 STATO.json ${k}: exit 2, nothing deleted" ($r.Code -eq 2 -and (LHas $fx 'task/ACT1-foo')) "code=$($r.Code) $($r.Text)"
        }
        # BOM + CRLF is valid
        Set-Stato $fx (Stato-Json @{ 'ACT1' = @('lanciata', 0) }) $true "`r`n"
        $r = Std $fx @('-Apply')
        Check 'S9 STATO.json with BOM and CRLF is accepted' ($r.Code -eq 0 -and (LHas $fx 'task/ACT1-foo') -and $r.Text -match 'active 1') "code=$($r.Code) $($r.Text)"
        # non-ASCII task id in a value (note) is harmless
        [IO.File]::WriteAllText($sf, '{ "task": { "ACT1": { "stato": "gate", "note": "' + [char]0x00FC + '" } } }', $utf8)
        $r = Std $fx
        Check 'S9 non-ASCII note in STATO.json accepted' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"
        # hostile -StatoDir values
        $junc = Join-Path $fx.Root 'sjunc'; New-Item -ItemType Junction -Path $junc -Target $fx.Stato | Out-Null; $script:junctions += $junc
        $inRepo = Join-Path $fx.Work 'st'; New-Item -ItemType Directory -Path $inRepo -Force | Out-Null
        [IO.File]::WriteAllText((Join-Path $inRepo 'STATO.json'), '{ "task": {} }', $utf8)
        $sd = [ordered]@{ 'relative' = 'stato'; 'UNC' = ('\\localhost\' + $fx.Stato.Substring(0, 1) + '$' + $fx.Stato.Substring(2)); 'device' = ('\\?\' + $fx.Stato); 'junction' = $junc; 'inside repo' = $inRepo; 'ADS' = ($fx.Stato + '::$DATA') }
        foreach ($k in $sd.Keys) {
            $r = RunSync $fx @('-Repo', $fx.Work, '-StatoDir', $sd[$k])
            Check "S9 -StatoDir $k exits 2" ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
        }
    }

    # ---------------------------------------------------------------- S10 env + S11 timeouts
    if (Want 'S10') {
        $fx = New-Fix 's10'
        Commit $fx.Work 'a.txt' "a`n" 'ahead'
        $dump = Join-Path $fx.Root 'hookenv.txt'
        $hook = Join-Path $fx.Work '.git\hooks\pre-push'
        [IO.File]::WriteAllText($hook, ("#!/bin/sh`nenv > `"" + ($dump -replace '\\', '/') + "`"`nexit 0`n"), $utf8)
        $r = Std $fx @('-Push') @{ RYZHUK_CANARY_SECRET = 'canary-secret-value-123'; GITHUB_TOKEN = 'ghp_canarycanarycanarycanarycanary1234'; GIT_ASKPASS = 'canary-askpass'; AWS_SECRET_ACCESS_KEY = 'canary-aws' }
        $envText = ''; if (Test-Path -LiteralPath $dump) { $envText = [IO.File]::ReadAllText($dump) }
        Check 'S10 the push (and its hook) really ran with an environment' ($r.Code -eq 0 -and $envText -match 'PATH=') "code=$($r.Code) $($r.Text)"
        Check 'S10 secrets in the caller environment are not inherited by git or its hooks' ($envText -notmatch 'canary' -and $envText -notmatch 'GITHUB_TOKEN' -and $envText -match 'GIT_TERMINAL_PROMPT=0') $envText
    }
    if (Want 'S11') {
        $fx = New-Fix 's11'
        Commit $fx.Work 'a.txt' "a`n" 'ahead'
        $hook = Join-Path $fx.Work '.git\hooks\pre-push'
        [IO.File]::WriteAllText($hook, "#!/bin/sh`nsleep 60`nexit 0`n", $utf8)
        $r = RunSync $fx @('-Repo', $fx.Work, '-StatoDir', $fx.Stato, '-Push', '-GitTimeoutSec', '5')
        Check ("S11 a hanging git push is killed at the timeout: returns in time ({0}s), exit 1" -f [int]$r.Secs) ($r.Secs -lt 45 -and $r.Code -eq 1 -and $r.Text -match 'timed out') "secs=$([int]$r.Secs) code=$($r.Code) $($r.Text)"
        $fb = New-Fix 's11b'
        Commit $fb.Work 'a.txt' "a`n" 'ahead'
        $hook = Join-Path $fb.Work '.git\hooks\pre-push'
        [IO.File]::WriteAllText($hook, "#!/bin/sh`nsleep 40 &`nexit 0`n", $utf8)
        $r = RunSync $fb @('-Repo', $fb.Work, '-StatoDir', $fb.Stato, '-Push', '-GitTimeoutSec', '5')
        Check ("S11b a detached grandchild holding the pipes does not hang the script ({0}s)" -f [int]$r.Secs) ($r.Secs -lt 30 -and $r.Code -ne -99) "secs=$([int]$r.Secs) code=$($r.Code)"
    }

    # ---------------------------------------------------------------- S12 usage
    if (Want 'S12') {
        $fx = New-Fix 's12'
        MkMerged $fx 'topic/keep'
        Set-Stato $fx '{ "task": {} }'
        foreach ($a in @(@('-Force'), @('foo'), @('-GitTimeoutSec', '0'), @('-GitTimeoutSec', '99999'), @('extra'))) {
            $r = Std $fx (@('-Apply') + $a)
            Check ("S12 wrong argument '" + ($a -join ' ') + "' exits 2, nothing deleted") ($r.Code -eq 2 -and (LHas $fx 'topic/keep')) "code=$($r.Code) $($r.Text)"
        }
        $r = RunSync $fx @('-Repo', $fx.Work, '-StatoDir', $fx.Stato, '-Apply', '-Apply')
        Check 'S12 duplicate -Apply is rejected, nothing deleted' ($r.Code -ne 0 -and (LHas $fx 'topic/keep')) "code=$($r.Code)"
        $fn = New-Fix 's12n'
        [void](G $fn.Work @('remote', 'remove', 'origin'))
        $r = Std $fn
        Check 'S12 no origin remote: exit 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
        $fo = New-Fix 's12o'
        Get-ChildItem -LiteralPath $fo.Origin -Recurse -Force | ForEach-Object { try { $_.Attributes = 'Normal' } catch { } }; [IO.Directory]::Delete($fo.Origin, $true)
        $r = Std $fo
        Check 'S12 origin unreachable (fetch fails): exit 2, fail closed' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- S13 production default invocation
    if (Want 'S13') {
        $fx = New-Fix 's13'
        New-Item -ItemType Directory -Path (Join-Path $fx.Work 'scripts') -Force | Out-Null
        if (Test-Path -LiteralPath $sync) { Copy-Item -LiteralPath $sync -Destination (Join-Path $fx.Work 'scripts\sync-git.ps1') }
        else { [IO.File]::WriteAllText((Join-Path $fx.Work 'scripts\sync-git.ps1'), "# missing`n", $utf8) }
        [void](G $fx.Work @('add', '-A')); [void](G $fx.Work @('commit', '-q', '-m', 'add scripts')); [void](G $fx.Work @('push', '-q', 'origin', 'main'))
        MkMerged $fx 'topic/stray'
        MkUnmerged $fx 'topic/unmerged'
        $before = Snap $fx
        $copy = Join-Path $fx.Work 'scripts\sync-git.ps1'
        $psi = New-Object Diagnostics.ProcessStartInfo
        $psi.FileName = (Get-Command powershell -CommandType Application | Select-Object -First 1).Source
        $psi.Arguments = '-NoProfile -File ' + (Q $copy)
        $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.RedirectStandardInput = $true
        $psi.WorkingDirectory = $fx.Root; $psi.EnvironmentVariables['USERPROFILE'] = $fx.Home
        $p = [Diagnostics.Process]::Start($psi); $to = $p.StandardOutput.ReadToEndAsync(); $te = $p.StandardError.ReadToEndAsync(); $p.StandardInput.Close()
        [void]$p.WaitForExit(150000); [void]$to.Wait(5000); [void]$te.Wait(5000)
        $txt = $to.Result + $te.Result
        $after = Snap $fx
        Check 'S13 default invocation (no arguments, repo = parent of scripts/): reads, reports STRAY, exit 1' ($p.ExitCode -eq 1 -and $txt -match 'STRAY topic/stray merged' -and $txt -match 'STRAY topic/unmerged unmerged' -and $txt -match '(?m)^SYNC main ahead 0 behind 0 branches-local 2 branches-remote 2 worktrees 0 active 0' ) "code=$($p.ExitCode) $txt"
        Check 'S13 default invocation is read-only: refs, status and files identical before/after, no bundle written' ($before -ceq $after -and -not (Test-Path -LiteralPath $fx.Bundles)) 'snapshots differ'
    }

    # ---------------------------------------------------------------- S14 close-task lock, dirty / non-main push
    if (Want 'S14') {
        $fx = New-Fix 's14'
        MkMerged $fx 'topic/keep'
        Set-Stato $fx '{ "task": {} }'
        $lock = Join-Path $fx.Work '.git\ryzhuk-close-task.lock'
        [IO.File]::WriteAllText($lock, [string]$PID, $utf8)
        $r = Std $fx @('-Apply')
        Check 'S14 a live close-task lock: -Apply refuses, exit 1, branch kept' ($r.Code -eq 1 -and $r.Text -match 'REFUSE' -and (LHas $fx 'topic/keep')) "code=$($r.Code) $($r.Text)"
        Remove-Item -LiteralPath $lock -Force
        $r = Std $fx @('-Apply')
        Check 'S14 lock gone: -Apply proceeds' ($r.Code -eq 0 -and -not (LHas $fx 'topic/keep'))
        $fd = New-Fix 's14d'
        Commit $fd.Work 'a.txt' "a`n" 'ahead'
        $old = OSha $fd
        [IO.File]::WriteAllText((Join-Path $fd.Work 'dirty.txt'), "x`n", $utf8)
        $r = Std $fd @('-Push')
        Check 'S14 -Push from a dirty checkout refuses, nothing pushed, exit 1' ($r.Code -eq 1 -and $r.Text -match 'REFUSE push' -and (OSha $fd) -ceq $old) "code=$($r.Code) $($r.Text)"
        Remove-Item -LiteralPath (Join-Path $fd.Work 'dirty.txt') -Force
        [void](G $fd.Work @('checkout', '-q', '-b', 'side'))
        $r = Std $fd @('-Push')
        Check 'S14 -Push from a non-main checkout refuses, nothing pushed, exit 1' ($r.Code -eq 1 -and $r.Text -match 'REFUSE push' -and (OSha $fd) -ceq $old) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- S15 scan-range guard (SCAN2): the scanned commits cannot suppress the scan
    if (Want 'S15') {
        # the inline allow marker is assembled at run time: this file must not carry it as a literal (the guard would refuse the commit holding it)
        $mk = 'gitleaks' + ':allow'
        function CommitAt($fx, [string]$rel, [string]$text, [string]$msg = 'c', [byte[]]$bytes = $null) {
            $full = Join-Path $fx.Work $rel
            New-Item -ItemType Directory -Path (Split-Path -Parent $full) -Force | Out-Null
            if ($bytes) { [IO.File]::WriteAllBytes($full, $bytes) } else { [IO.File]::WriteAllText($full, $text, $utf8) }
            [void](G $fx.Work @('add', '--', $rel)); [void](G $fx.Work @('commit', '-q', '-m', $msg))
        }
        # a refused push: exit 11, origin and the whole repo state unchanged, one reason line, no line content
        function RefusedPush([string]$id, $fx, [string]$pattern, [string]$leak = 'LINE-CONTENT-MUST-NOT-APPEAR') {
            $old = OSha $fx; $snap = Snap $fx
            $r = Std $fx @('-Push')
            Check "$id -Push exits 11, nothing pushed, state unchanged, reason matches" ($r.Code -eq 11 -and (OSha $fx) -ceq $old -and (Snap $fx) -ceq $snap -and $r.Text -match $pattern) "code=$($r.Code) $($r.Text)"
            Check "$id never prints the line content" ($r.Text -notmatch [regex]::Escape($leak))
        }

        # a: an added line carrying the marker (any case) hides nothing: refused, naming the file
        foreach ($variant in 'lower', 'upper') {
            $f = New-Fix "s15a-$variant"
            $m = if ($variant -eq 'upper') { $mk.ToUpperInvariant() } else { $mk }
            CommitAt $f 'notes.txt' "value = 1 # $m LINE-CONTENT-MUST-NOT-APPEAR`n" 'adds the marker'
            RefusedPush "S15a ($variant)" $f 'STOP 11 .*notes\.txt'
        }
        # a2: added in one commit, removed by the next one: the net diff is empty but every commit is scanned by gitleaks
        $f = New-Fix 's15a2'
        CommitAt $f 'notes.txt' "x # $mk LINE-CONTENT-MUST-NOT-APPEAR`n" 'adds the marker'
        CommitAt $f 'notes.txt' "x`n" 'removes it again'
        RefusedPush 'S15a2 (added then removed in the range)' $f 'STOP 11 .*notes\.txt'
        # a3: non-ASCII + space path
        $f = New-Fix 's15a3'
        CommitAt $f ("d$uni/n$uni.txt") "k = v # $mk LINE-CONTENT-MUST-NOT-APPEAR`n" 'unicode path'
        RefusedPush 'S15a3 (non-ASCII path with a space; the child writes its stdout in the ANSI page, so only the ASCII part is matched)' $f 'STOP 11 .*/n[^/]*\.txt'
        # a4: CRLF and BOM files
        $f = New-Fix 's15a4'
        CommitAt $f 'crlf.txt' '' 'crlf+bom' ([byte[]]([byte[]](0xEF, 0xBB, 0xBF) + $utf8.GetBytes("a`r`nb # $mk LINE-CONTENT-MUST-NOT-APPEAR`r`n")))
        RefusedPush 'S15a4 (BOM + CRLF file)' $f 'STOP 11 .*crlf\.txt'

        # b: scanner config / baseline files in the range (any depth, any case, also a deletion) are refused with the path
        $cfgCases = [ordered]@{
            'modified .gitleaks.toml'        = @{ Path = '.gitleaks.toml'; Seed = "[extend]`nuseDefault = true`n"; Text = "[extend]`nuseDefault = true`n# edited`n" }
            'added .gitleaksignore'          = @{ Path = '.gitleaksignore'; Seed = $null; Text = "abc:def:1`n" }
            'added sub/.gitleaksbaseline'    = @{ Path = 'sub/.gitleaksbaseline'; Seed = $null; Text = "[]`n" }
            'upper-case .GITLEAKSIGNORE'     = @{ Path = 'deep/er/.GITLEAKSIGNORE'; Seed = $null; Text = "x`n" }
            'non-ASCII dir .gitleaks.toml'   = @{ Path = ("d$uni/.gitleaks.toml"); Seed = $null; Text = "[extend]`nuseDefault = true`n" }
            'deleted .gitleaksignore'        = @{ Path = '.gitleaksignore'; Seed = "old:entry:1`n"; Text = $null }
        }
        $ci = 0
        foreach ($k in $cfgCases.Keys) {
            $ci++; $c = $cfgCases[$k]
            $f = New-Fix "s15b$ci"
            if ($null -ne $c.Seed) { CommitAt $f $c.Path $c.Seed 'seed'; [void](G $f.Work @('push', '-q', 'origin', 'main')) }
            if ($null -ne $c.Text) { CommitAt $f $c.Path $c.Text 'config change' }
            else { [void](G $f.Work @('rm', '-q', '--', $c.Path)); [void](G $f.Work @('commit', '-q', '-m', 'delete config')) }
            RefusedPush "S15b ($k)" $f ('STOP 11 .*' + [regex]::Escape((Split-Path -Leaf $c.Path)))
        }
        # b2: a path git has to quote (a tab is not planted on disk: it goes through the index and is hidden from `git status`)
        $f = New-Fix 's15b2'
        $blob = (G $f.Work @('rev-parse', 'HEAD:README.md')) | Select-Object -First 1
        $qp = "x`ty.gitleaksignore"
        [void](G $f.Work @('-c', 'core.protectNTFS=false', 'update-index', '--add', '--cacheinfo', "100644,$blob,$qp"))
        $okIdx = ($script:gx -eq 0)
        [void](G $f.Work @('commit', '-q', '-m', 'quoted path'))
        [void](G $f.Work @('-c', 'core.protectNTFS=false', 'update-index', '--skip-worktree', '--', $qp))
        if ($okIdx) { RefusedPush 'S15b2 (path git quotes, leaf is a scanner file)' $f 'STOP 11 .*gitleaks' }
        else { Check 'S15b2 (this git cannot index the quoted path: not applicable)' $true }

        # c: the normal range is unchanged (gitleaks words without the marker, a file that merely looks similar)
        $f = New-Fix 's15c'
        CommitAt $f 'docs.md' "gitleaks allow list and gitleaks: allow (with a space) are only words here`n" 'prose'
        CommitAt $f 'gitleaks-notes.txt' "notes`n" 'similar name, not a scanner file'
        CommitAt $f 'my.gitleaks.toml.txt' "notes`n" 'leaf does not start with the scanner prefix'
        $r = Std $f @('-Push')
        Check 'S15c a normal range is pushed as before (exit 0, publish branch == main, origin main untouched)' ($r.Code -eq 0 -and (Pubd $f)) "code=$($r.Code) $($r.Text)"

        # d: a line that held the marker and is only REMOVED (the base already published it) is not refused
        $f = New-Fix 's15d'
        CommitAt $f 'old.txt' "keep`nvalue # $mk`nkeep2`n" 'published with the marker'
        [void](G $f.Work @('push', '-q', 'origin', 'main'))
        CommitAt $f 'old.txt' "keep`nvalue`nkeep2`n" 'removes the marker'
        $r = Std $f @('-Push')
        Check 'S15d a removed marker line is not refused (exit 0, pushed)' ($r.Code -eq 0 -and (Pubd $f)) "code=$($r.Code) $($r.Text)"
        $f = New-Fix 's15d2'
        CommitAt $f 'old.txt' "keep`nvalue # $mk`nkeep2`n" 'published with the marker'
        [void](G $f.Work @('push', '-q', 'origin', 'main'))
        CommitAt $f 'old.txt' "keep`nvalue # $mk`nkeep2 changed`n" 'edits another line, marker line untouched'
        $r = Std $f @('-Push')
        Check 'S15d2 an unrelated edit next to an already published marker line is not refused (exit 0)' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"

        # e: hostile pass
        $f = New-Fix 's15e1'
        CommitAt $f 'split.txt' "gitleaks:`nallow`ngit`nleaks:allow`n" 'marker split across lines'
        $r = Std $f @('-Push')
        Check 'S15e1 hostile: a marker split across lines is no marker (exit 0, pushed)' ($r.Code -eq 0 -and (Pubd $f)) "code=$($r.Code) $($r.Text)"
        $f = New-Fix 's15e2'
        CommitAt $f 'blob.bin' '' 'binary' ([byte[]]([byte[]](0, 1, 2, 0) + $utf8.GetBytes("# $mk") + [byte[]](0, 0)))
        $r = Std $f @('-Push')
        Check 'S15e2 hostile: a marker inside a binary file is ignored (exit 0, pushed)' ($r.Code -eq 0 -and (Pubd $f)) "code=$($r.Code) $($r.Text)"
        $f = New-Fix 's15e3'
        $sb = New-Object Text.StringBuilder
        1..60000 | ForEach-Object { [void]$sb.Append("old line $_ " + ('a' * 60) + "`n") }
        [void]$sb.Append("# $mk`n")
        CommitAt $f 'big.txt' $sb.ToString() 'big file with a marker'
        [void](G $f.Work @('push', '-q', 'origin', 'main'))
        $sb2 = New-Object Text.StringBuilder
        1..60000 | ForEach-Object { [void]$sb2.Append("new line $_ " + ('b' * 60) + "`n") }
        CommitAt $f 'big.txt' $sb2.ToString() 'rewrites the whole big file'
        RefusedPush 'S15e3 hostile (oversize diff, fail closed)' $f 'STOP 11 .*larger than 4 MB'
        $f = New-Fix 's15e4'
        CommitAt $f 'a.txt' "x`n" 'ahead'
        $old = OSha $f
        $r = Std $f @('-Push', '-AllowScanConfigChange')
        Check 'S15e4 hostile: an unknown override flag is a usage error (exit 2), nothing pushed' ($r.Code -eq 2 -and (OSha $f) -ceq $old) "code=$($r.Code) $($r.Text)"
        $r = Std $f @('-Push', '-Push')
        Check 'S15e5 hostile: a duplicated flag fails at parameter binding (non-zero), nothing pushed' ($r.Code -ne 0 -and (OSha $f) -ceq $old) "code=$($r.Code) $($r.Text)"
        # a read-only run (no -Push) does no scan: a marker in the unpushed range does not change its verdict (ahead 1 -> exit 1, no STOP 11)
        $f = New-Fix 's15e6'
        CommitAt $f 'notes.txt' "v # $mk`n" 'adds the marker'
        $r = Std $f @()
        Check 'S15e6 default read-only run is unaffected (exit 1 because ahead, no STOP 11)' ($r.Code -eq 1 -and $r.Text -notmatch 'STOP 11') "code=$($r.Code) $($r.Text)"

        # f: line-framing divergence: a lone CR inside the added line. git and gitleaks see ONE line (the marker is honoured by gitleaks),
        # a guard that splits on a lone CR would see the marker on a fragment without the '+' and pass it.
        $fakeKey = 'gh' + 'p_' + ('A1b2' * 9)
        $f = New-Fix 's15f'
        CommitAt $f 'cr.txt' '' 'lone CR before the marker' ([byte[]]($utf8.GetBytes("token=`"$fakeKey`" #") + [byte[]](13) + $utf8.GetBytes("$mk`n")))
        RefusedPush 'S15f (lone CR splits the marker onto a fragment)' $f 'STOP 11 .*cr\.txt' $fakeKey
        $f = New-Fix 's15f2'
        CommitAt $f 'cr.txt' '' 'CR-only file' ([byte[]]($utf8.GetBytes("a") + [byte[]](13) + $utf8.GetBytes("b # $mk") + [byte[]](13) + $utf8.GetBytes("c")))
        RefusedPush 'S15f2 (CR-only line endings, marker in the middle)' $f 'STOP 11 .*cr\.txt'

        # g: gitleaks is called with --ignore-gitleaks-allow (the scanner must not honour the marker at all); a fake gitleaks on PATH records its arguments
        $stubDir = Join-Path $tmpRoot 'glstub'
        New-Item -ItemType Directory -Path $stubDir -Force | Out-Null
        [IO.File]::WriteAllText((Join-Path $stubDir 'gitleaks.cmd'), "@echo off`r`necho %* >> `"%~dp0args.txt`"`r`nexit /b 0`r`n", (New-Object Text.ASCIIEncoding))
        $f = New-Fix 's15g'
        CommitAt $f 'a.txt' "x`n" 'ahead'
        $argsFile = Join-Path $stubDir 'args.txt'
        if (Test-Path -LiteralPath $argsFile) { Remove-Item -LiteralPath $argsFile -Force }
        $r = Std $f @('-Push') @{ PATH = ($stubDir + ';' + $env:PATH) }
        $argText = if (Test-Path -LiteralPath $argsFile) { [IO.File]::ReadAllText($argsFile) } else { '' }
        Check 'S15g -Push calls gitleaks with --ignore-gitleaks-allow (production default invocation, fake gitleaks records the arguments)' ($r.Code -eq 0 -and $argText -match '--ignore-gitleaks-allow' -and $argText -match 'detect') "code=$($r.Code) args=$argText $($r.Text)"

        # h: silent output truncation is a refusal. The caps can only be LOWERED, and only with RYZHUK_SELFTEST=1 (a seam like close-task's).
        $capEnv = @{ RYZHUK_SELFTEST = '1' }
        # h1: oldest commit changes the scanner config, a newer one adds many long-named files that are listed first
        $f = New-Fix 's15h1'
        CommitAt $f '.gitleaks.toml' "[extend]`nuseDefault = true`n" 'seed config'
        [void](G $f.Work @('push', '-q', 'origin', 'main'))
        CommitAt $f '.gitleaks.toml' "[extend]`nuseDefault = true`n# edited`n" 'edits the config (oldest in the range)'
        foreach ($i in 1..40) { [IO.File]::WriteAllText((Join-Path $f.Work ("long-name-" + ('x' * 60) + "-$i.txt")), "f$i`n", $utf8) }
        [void](G $f.Work @('add', '-A')); [void](G $f.Work @('commit', '-q', '-m', 'many files'))
        $old = OSha $f; $snap = Snap $f
        $r = Std $f @('-Push') ($capEnv + @{ RYZHUK_SCANGUARD_MAXOUT = '1000' })
        Check 'S15h1 output cut at the cap before the .gitleaks path: refused (exit 11, truncated), nothing pushed' ($r.Code -eq 11 -and $r.Text -match 'STOP 11 .*truncat' -and (OSha $f) -ceq $old -and (Snap $f) -ceq $snap) "code=$($r.Code) $($r.Text)"
        # h2: the diff read (second call) is cut while the path list fits
        $f = New-Fix 's15h2'
        CommitAt $f 'n.txt' ("v # $mk " + ('p' * 300) + "`n") 'long marker line'
        $old = OSha $f
        $r = Std $f @('-Push') ($capEnv + @{ RYZHUK_SCANGUARD_MAXOUT = '200' })
        Check 'S15h2 diff output cut at the cap: refused (exit 11, truncated), nothing pushed' ($r.Code -eq 11 -and $r.Text -match 'STOP 11 .*truncat' -and (OSha $f) -ceq $old) "code=$($r.Code) $($r.Text)"
        # h3: character cap on the path list
        $f = New-Fix 's15h3'
        foreach ($i in 1..6) { CommitAt $f ("path-number-$i.txt") "x$i`n" "c$i" }
        $old = OSha $f
        $r = Std $f @('-Push') ($capEnv + @{ RYZHUK_SCANGUARD_MAXPATHCHARS = '30' })
        Check 'S15h3 path list over the character cap: refused (exit 11), nothing pushed' ($r.Code -eq 11 -and $r.Text -match 'STOP 11 .*(characters|path list)' -and (OSha $f) -ceq $old) "code=$($r.Code) $($r.Text)"
        # h4: hostile - the same cap variables WITHOUT RYZHUK_SELFTEST=1 are ignored (production behaviour unchanged: the push goes through)
        $f = New-Fix 's15h4'
        foreach ($i in 1..3) { CommitAt $f ("p-$i.txt") "x$i`n" "c$i" }
        $r = Std $f @('-Push') @{ RYZHUK_SCANGUARD_MAXOUT = '5'; RYZHUK_SCANGUARD_MAXPATHCHARS = '5' }
        Check 'S15h4 hostile: cap variables without RYZHUK_SELFTEST=1 are ignored (exit 0, pushed)' ($r.Code -eq 0 -and (Pubd $f)) "code=$($r.Code) $($r.Text)"
        # h5: hostile - a non-numeric or zero cap under the seam is a refusal, never "no limit"
        $f = New-Fix 's15h5'
        CommitAt $f 'a.txt' "x`n" 'ahead'
        $old = OSha $f
        $r = Std $f @('-Push') ($capEnv + @{ RYZHUK_SCANGUARD_MAXOUT = 'abc' })
        Check 'S15h5 hostile: garbage cap value under the seam never switches the limit off (exit 0 pushed with the default cap, or refused, never an unscanned crash)' (($r.Code -eq 0 -and (Pubd $f)) -or ($r.Code -eq 11 -and (OSha $f) -ceq $old)) "code=$($r.Code) $($r.Text)"
    }

    # ================================================================ SYNC2: -Pull, -Auto, status file
    # Written before the implementation (red first): without -Pull/-Auto in sync-git.ps1 every case below fails (the switch is an unknown argument, exit 2).
    function St($fx) {
        $f = Join-Path $fx.Work '.git\sync-status.json'
        if (-not (Test-Path -LiteralPath $f -PathType Leaf)) { return $null }
        try { return ([IO.File]::ReadAllText($f, $utf8) | ConvertFrom-Json) } catch { return $null }
    }
    function StOk($st, [string]$mode, [string]$result) { return ($null -ne $st -and $st.mode -ceq $mode -and $st.result -ceq $result) }
    # local state only: the script's own fetch legitimately moves refs/remotes/origin/*
    function SnapL($fx) {
        $s = @()
        $s += (G $fx.Work @('for-each-ref', '--format=%(refname) %(objectname)', 'refs/heads'))
        $s += (G $fx.Origin @('for-each-ref', '--format=%(refname) %(objectname)'))
        $s += (G $fx.Work @('status', '--porcelain', '--untracked-files=all'))
        $s += (G $fx.Work @('symbolic-ref', 'HEAD'))
        Get-ChildItem -LiteralPath $fx.Work -Recurse -File -Force | Where-Object { $_.FullName -notlike '*\.git\*' } | Sort-Object FullName | ForEach-Object { $s += ($_.FullName.Substring($fx.Work.Length) + ' ' + (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash) }
        return ($s -join "`n")
    }
    # origin gets one more commit made from a second clone: local main is strictly behind
    function MkBehind($fx, [string]$file = 'o.txt', [byte[]]$bytes = $null) {
        $other = Join-Path $fx.Root 'other'
        [void](G $fx.Root @('clone', '-q', $fx.Origin, $other))
        [void](G $other @('config', 'user.name', 'T')); [void](G $other @('config', 'user.email', 't@x.invalid')); [void](G $other @('config', 'core.autocrlf', 'false'))
        if ($bytes) { [IO.File]::WriteAllBytes((Join-Path $other $file), $bytes); [void](G $other @('add', '--', $file)); [void](G $other @('commit', '-q', '-m', 'on origin')) }
        else { Commit $other $file "o`n" 'on origin' }
        [void](G $other @('push', '-q', 'origin', 'main'))
    }
    function FakeGitleaks($fx, [int]$exit) {
        $bin = Join-Path $fx.Root 'fakebin2'
        New-Item -ItemType Directory -Path $bin -Force | Out-Null
        [IO.File]::WriteAllText((Join-Path $bin 'gitleaks.cmd'), "@echo off`r`nexit /b $exit`r`n", (New-Object Text.ASCIIEncoding))
        return @{ PATH = ($bin + ';' + $env:PATH) }
    }

    # ---------------------------------------------------------------- P1 -Pull fast-forwards a behind-only clean main
    if (Want 'P1') {
        $fx = New-Fix 'p1'
        MkBehind $fx
        $oTip = OSha $fx
        $r = Std $fx @('-Pull') @{ GITHUB_TOKEN = 'ghp_P1SECRET0123456789abcdef0123456789' }
        $st = St $fx
        Check 'P1 behind-only + clean main: -Pull fast-forwards, PULLED line, then aligned, exit 0' ($r.Code -eq 0 -and $r.Text -match '(?m)^PULLED [0-9a-f]{7}\.\.[0-9a-f]{7}' -and (Sha $fx.Work 'refs/heads/main') -ceq $oTip -and $r.Text -match 'SYNC main ahead 0 behind 0 ') "code=$($r.Code) $($r.Text)"
        Check 'P1 the new file is in the working tree and the checkout is clean' ((Test-Path -LiteralPath (Join-Path $fx.Work 'o.txt')) -and (G $fx.Work @('status', '--porcelain')).Count -eq 0)
        Check 'P1 no merge commit: main has the origin commit as its single new first-parent step' ((G $fx.Work @('rev-list', '--merges', '--count', 'main'))[0] -ceq '0')
        Check 'P1 status file: mode pull, result pulled, action pull, ahead 0 behind 0, ISO timestamp' ((StOk $st 'pull' 'pulled') -and $st.action -ceq 'pull' -and $st.ahead -eq 0 -and $st.behind -eq 0 -and "$($st.timestamp)" -match '\A\d{4}-\d\d-\d\dT\d\d:\d\d:\d\dZ\z' -and $null -ne $st.reason -and $null -ne $st.stray_count) "status=$($st | ConvertTo-Json -Compress)"
        $raw = [IO.File]::ReadAllBytes((Join-Path $fx.Work '.git\sync-status.json'))
        Check 'P1 status file is UTF-8 without BOM and holds no secret from the environment' ($raw.Length -gt 2 -and -not ($raw[0] -eq 0xEF -and $raw[1] -eq 0xBB) -and $utf8.GetString($raw) -notmatch 'P1SECRET')
        Check 'P1 no temp file is left next to the status file' (@(Get-ChildItem -LiteralPath (Join-Path $fx.Work '.git') -Filter 'sync-status.*.tmp' -Force).Count -eq 0)
        $r = Std $fx @('-Pull')
        Check 'P1 replay -Pull when aligned: exit 0, no PULLED line, status aligned' ($r.Code -eq 0 -and (Lines $r 'PULLED ').Count -eq 0 -and (StOk (St $fx) 'pull' 'aligned')) "code=$($r.Code) $($r.Text)"
        # odd content: CRLF text and a NUL-bearing binary arrive byte for byte; non-ASCII + space path
        $fb = New-Fix 'p1b'
        $crlf = [Text.Encoding]::ASCII.GetBytes("a`r`nb`r`n")
        MkBehind $fb 'crlf.txt' $crlf
        $r = Std $fb @('-Pull')
        Check 'P1b CRLF file pulled byte for byte, exit 0' ($r.Code -eq 0 -and [Convert]::ToBase64String([IO.File]::ReadAllBytes((Join-Path $fb.Work 'crlf.txt'))) -ceq [Convert]::ToBase64String($crlf)) "code=$($r.Code) $($r.Text)"
        $fn = New-Fix 'p1n'
        MkBehind $fn 'nul.bin' ([byte[]](0, 1, 0, 255, 0))
        $r = Std $fn @('-Pull')
        Check 'P1b NUL-bearing file pulled, exit 0' ($r.Code -eq 0 -and (Get-Item -LiteralPath (Join-Path $fn.Work 'nul.bin')).Length -eq 5) "code=$($r.Code) $($r.Text)"
        $fu = New-Fix 'p1u' $uni
        $uStato = Join-Path $fu.Root ('stato' + $uni); New-Item -ItemType Directory -Path $uStato -Force | Out-Null
        $fu.Stato = $uStato; Set-Stato $fu '{ "versione": 1, "task": {} }'
        MkBehind $fu ('f' + $uni.Trim() + '.txt')
        $r = Std $fu @('-Pull')
        Check 'P1u non-ASCII + space repo path: -Pull works, exit 0, status written' ($r.Code -eq 0 -and (StOk (St $fu) 'pull' 'pulled')) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- P2/P3 -Pull refuses a dirty checkout / another branch
    if (Want 'P2') {
        $variants = [ordered]@{
            'untracked file' = { param($fx) [IO.File]::WriteAllText((Join-Path $fx.Work 'dirty.txt'), "x`n", $utf8) }
            'unstaged edit'  = { param($fx) [IO.File]::WriteAllText((Join-Path $fx.Work 'README.md'), "edited`n", $utf8) }
            'staged edit'    = { param($fx) [IO.File]::WriteAllText((Join-Path $fx.Work 'README.md'), "staged`n", $utf8); [void](G $fx.Work @('add', '--', 'README.md')) }
        }
        $i = 0
        foreach ($k in $variants.Keys) {
            $i++
            $fx = New-Fix ("p2-$i")
            MkBehind $fx
            & $variants[$k] $fx
            $before = SnapL $fx
            $r = Std $fx @('-Pull')
            Check "P2 dirty checkout ($k): REFUSE pull, nothing changed, exit 1, status refused" ($r.Code -eq 1 -and $r.Text -match 'REFUSE pull' -and (SnapL $fx) -ceq $before -and (StOk (St $fx) 'pull' 'refused')) "code=$($r.Code) $($r.Text)"
        }
    }
    if (Want 'P3') {
        $fx = New-Fix 'p3'
        MkBehind $fx
        [void](G $fx.Work @('checkout', '-q', '-b', 'side'))
        $before = SnapL $fx
        $r = Std $fx @('-Pull')
        Check 'P3 another branch checked out: REFUSE pull, main and files unchanged, exit 1, status refused' ($r.Code -eq 1 -and $r.Text -match "REFUSE pull: the checkout is on 'side'" -and (SnapL $fx) -ceq $before -and (StOk (St $fx) 'pull' 'refused')) "code=$($r.Code) $($r.Text)"
        $fd = New-Fix 'p3d'
        MkBehind $fd
        [void](G $fd.Work @('checkout', '-q', '--detach'))
        $before = SnapL $fd
        $r = Std $fd @('-Pull')
        Check 'P3 detached HEAD: REFUSE pull, nothing changed, exit 1' ($r.Code -eq 1 -and $r.Text -match 'REFUSE pull' -and (SnapL $fd) -ceq $before) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- P4 diverged: STOP, never auto-resolved (-Pull and -Auto)
    if (Want 'P4') {
        foreach ($mode in @('-Pull', '-Auto')) {
            $fx = New-Fix ('p4' + $mode.Substring(1).ToLower())
            MkBehind $fx
            Commit $fx.Work 'l.txt' "l`n" 'local diverge'
            MkMerged $fx 'topic/done'
            $before = SnapL $fx
            $r = Std $fx @($mode)
            $st = St $fx
            Check "P4 diverged ($mode): STOP diverged ahead 1 behind 1, nothing changed (stray kept too), exit 1" ($r.Code -eq 1 -and $r.Text -match '(?m)^STOP diverged ahead 1 behind 1$' -and (SnapL $fx) -ceq $before) "code=$($r.Code) $($r.Text)"
            Check "P4 diverged ($mode): status result diverged" ($null -ne $st -and $st.result -ceq 'diverged' -and $st.ahead -eq 1 -and $st.behind -eq 1) "status=$($st | ConvertTo-Json -Compress)"
            Check "P4 diverged ($mode): no merge commit, history not rewritten" ((G $fx.Work @('rev-list', '--merges', '--count', 'main'))[0] -ceq '0')
        }
    }

    # ---------------------------------------------------------------- P5 live close-task lock
    if (Want 'P5') {
        foreach ($mode in @('-Pull', '-Auto')) {
            $fx = New-Fix ('p5' + $mode.Substring(1).ToLower())
            MkBehind $fx
            MkMerged $fx 'topic/done'
            $lock = Join-Path $fx.Work '.git\ryzhuk-close-task.lock'
            [IO.File]::WriteAllText($lock, [string]$PID, $utf8)
            $before = SnapL $fx
            $r = Std $fx @($mode)
            Check "P5 live close-task lock ($mode): REFUSE pull, nothing changed (stray kept), exit 1, status refused" ($r.Code -eq 1 -and $r.Text -match 'REFUSE pull: a close-task run holds its lock' -and (SnapL $fx) -ceq $before -and (St $fx).result -ceq 'refused') "code=$($r.Code) $($r.Text)"
            Remove-Item -LiteralPath $lock -Force
            $r = Std $fx @($mode)
            Check "P5 lock gone ($mode): pulls" ($r.Text -match '(?m)^PULLED ' -and (Sha $fx.Work 'refs/heads/main') -ceq (OSha $fx)) "code=$($r.Code) $($r.Text)"
        }
    }

    # ---------------------------------------------------------------- P6 HEAD leaves main between the check and the merge
    if (Want 'P6') {
        # seam: core.fsmonitor runs a shell script during the script's own `git status` (after the "is the checkout on main" check, before the
        # final re-check); it points HEAD at 'side' (same commit as main, so the tree stays clean and ONLY the HEAD re-check can catch it)
        $fx = New-Fix 'p6'
        MkBehind $fx
        [void](G $fx.Work @('branch', 'side', 'main'))
        $marker = Join-Path $fx.Root 'fsmonitor-ran.txt'
        $hook = Join-Path $fx.Root 'fsm.sh'
        $unixWork = $fx.Work -replace '\\', '/'; $unixMarker = $marker -replace '\\', '/'
        $sh = "#!/bin/sh`nif [ ! -f '$unixMarker' ]; then echo x > '$unixMarker'; git -C '$unixWork' symbolic-ref HEAD refs/heads/side; fi`nprintf '/\0'`n"
        [IO.File]::WriteAllText($hook, $sh, $utf8)
        [void](G $fx.Work @('config', 'core.fsmonitor', ($hook -replace '\\', '/')))
        $mainBefore = Sha $fx.Work 'refs/heads/main'
        $r = Std $fx @('-Pull')
        Check 'P6 the seam ran (HEAD was moved during the status check)' ((Test-Path -LiteralPath $marker) -and ((G $fx.Work @('symbolic-ref', 'HEAD'))[0] -ceq 'refs/heads/side')) "code=$($r.Code) $($r.Text)"
        Check 'P6 HEAD no longer on main right before the merge: REFUSE pull, main untouched, exit 1, status refused' ($r.Code -eq 1 -and $r.Text -match 'REFUSE pull: HEAD is no longer on main' -and (Sha $fx.Work 'refs/heads/main') -ceq $mainBefore -and (Sha $fx.Work 'refs/heads/side') -ceq $mainBefore -and (St $fx).result -ceq 'refused') "code=$($r.Code) $($r.Text)"
    }

    # S2f: an unmerged origin publish/main-<12hex> counts as a pending PR only if its tip is an ancestor of local main
    if (Want 'S2f') {
        $fx = New-Fix 's2f'
        [void](G $fx.Work @('checkout', '-q', '-b', 'tmp-hidden'))
        Commit $fx.Work 'hidden.txt' "unscanned work`n" 'hidden unmerged work'
        [void](G $fx.Work @('push', '-q', 'origin', 'refs/heads/tmp-hidden:refs/heads/publish/main-aaaaaaaaaaaa'))
        [void](G $fx.Work @('checkout', '-q', 'main'))
        [void](G $fx.Work @('branch', '-D', 'tmp-hidden'))
        $r = Std $fx
        Check 'S2f an unmerged publish/main-<12hex> whose tip is NOT an ancestor of main stays a stray (STRAY ... unmerged), exit 1' ($r.Code -eq 1 -and $r.Text -match '(?m)^STRAY origin/publish/main-aaaaaaaaaaaa unmerged') "code=$($r.Code) $($r.Text)"
        $r = Std $fx @('-Apply')
        Check 'S2f -Apply never deletes it (unmerged work kept on origin)' ((OHas $fx 'publish/main-aaaaaaaaaaaa') -and $r.Code -ne 0) "code=$($r.Code) $($r.Text)"
        $fy = New-Fix 's2fy'
        Commit $fy.Work 'a.txt' "a`n" 'ahead1'
        [void](G $fy.Work @('push', '-q', 'origin', 'refs/heads/main:refs/heads/publish/main-bbbbbbbbbbbb'))
        $r = Std $fy
        Check 'S2f control: the same name at a tip that IS an ancestor of main is a pending PR (no STRAY line)' ((Lines $r 'STRAY ').Count -eq 0) $r.Text
    }

    # ---------------------------------------------------------------- A1-A4 -Auto picks the safe action
    if (Want 'A1') {
        $fx = New-Fix 'a1'
        MkBehind $fx
        $r = Std $fx @('-Auto')
        Check 'A1 -Auto, behind only: pulls, exit 0, status mode auto result pulled' ($r.Code -eq 0 -and $r.Text -match '(?m)^PULLED ' -and (Sha $fx.Work 'refs/heads/main') -ceq (OSha $fx) -and (StOk (St $fx) 'auto' 'pulled')) "code=$($r.Code) $($r.Text)"
        $r = Std $fx @('-Auto')
        Check 'A1 -Auto replay when aligned: exit 0, status aligned' ($r.Code -eq 0 -and (StOk (St $fx) 'auto' 'aligned')) "code=$($r.Code) $($r.Text)"
    }
    if (Want 'A2') {
        $fx = New-Fix 'a2'
        $old = OSha $fx
        Commit $fx.Work 'a.txt' "a`n" 'ahead'
        $r = Std $fx @('-Auto') (FakeGitleaks $fx 0)
        Check 'A2 -Auto, ahead only, gitleaks clean: pushes (fast-forward), exit 0, status pushed' ($r.Code -eq 0 -and $r.Text -match '(?m)^PUBLISHED pr main ' -and (Pubd $fx) -and (OSha $fx) -ceq $old -and (StOk (St $fx) 'auto' 'pending-pr')) "code=$($r.Code) $($r.Text) $(St $fx)"
        $r = Std $fx @('-Auto') (FakeGitleaks $fx 0)
        Check 'A2 -Auto replay while the PR is still pending: exit 0, status stays pending-pr (non-publication is not silent)' ($r.Code -eq 0 -and (StOk (St $fx) 'auto' 'pending-pr')) "code=$($r.Code) $($r.Text)"
        $fb = New-Fix 'a2b'
        $oldB = OSha $fb
        Commit $fb.Work 'a.txt' "a`n" 'ahead'
        $r = Std $fb @('-Auto') (FakeGitleaks $fb 1)
        Check 'A2b -Auto, ahead only, gitleaks finds something: exit 11, nothing pushed, status error' ($r.Code -eq 11 -and (OSha $fb) -ceq $oldB -and (StOk (St $fb) 'auto' 'error')) "code=$($r.Code) $($r.Text)"
        $fc = New-Fix 'a2c'
        $oldC = OSha $fc
        Commit $fc.Work 'a.txt' "a`n" 'ahead'
        $path = (($env:PATH -split ';') | Where-Object { $_ -and -not (Test-Path -LiteralPath (Join-Path $_ 'gitleaks.exe') -ErrorAction SilentlyContinue) }) -join ';'
        $r = Std $fc @('-Auto') @{ PATH = $path }
        Check 'A2c -Auto, ahead only, gitleaks missing from PATH: exit 11, nothing pushed (fail closed)' ($r.Code -eq 11 -and (OSha $fc) -ceq $oldC) "code=$($r.Code) $($r.Text)"
        $fd = New-Fix 'a2d'
        $oldD = OSha $fd
        Commit $fd.Work 'a.txt' "a`n" 'ahead'
        [IO.File]::WriteAllText((Join-Path $fd.Work 'dirty.txt'), "x`n", $utf8)
        $r = Std $fd @('-Auto') (FakeGitleaks $fd 0)
        Check 'A2d -Auto, ahead but dirty checkout: REFUSE push, nothing pushed, exit 1' ($r.Code -eq 1 -and $r.Text -match 'REFUSE push' -and (OSha $fd) -ceq $oldD) "code=$($r.Code) $($r.Text)"
    }
    if (Want 'A3') {
        $fx = New-Fix 'a3'
        MkBehind $fx
        Commit $fx.Work 'l.txt' "l`n" 'local diverge'
        $oldO = OSha $fx
        $oldM = Sha $fx.Work 'refs/heads/main'
        $r = Std $fx @('-Auto') (FakeGitleaks $fx 0)
        Check 'A3 -Auto, diverged: STOP diverged, neither pull nor push, refs unchanged, exit 1, status diverged' ($r.Code -eq 1 -and $r.Text -match 'STOP diverged ahead 1 behind 1' -and (OSha $fx) -ceq $oldO -and (Sha $fx.Work 'refs/heads/main') -ceq $oldM -and (St $fx).result -ceq 'diverged') "code=$($r.Code) $($r.Text)"
    }
    if (Want 'A4') {
        $fx = New-Fix 'a4'
        MkMerged $fx 'topic/done'
        MkUnmerged $fx 'topic/wip'
        $wipSha = Sha $fx.Work 'refs/heads/topic/wip'
        $r = Std $fx @('-Auto')
        $st = St $fx
        Check 'A4 -Auto, aligned: the MERGED stray is deleted locally and on origin' ($r.Text -match 'DELETED local topic/done' -and -not (LHas $fx 'topic/done') -and -not (OHas $fx 'topic/done')) "code=$($r.Code) $($r.Text)"
        Check 'A4 -Auto: the UNMERGED stray is kept (local and remote), reported as STRAY, NOT bundled' ((LHas $fx 'topic/wip') -and (OHas $fx 'topic/wip') -and (Sha $fx.Work 'refs/heads/topic/wip') -ceq $wipSha -and $r.Text -match 'STRAY topic/wip unmerged' -and -not (Test-Path -LiteralPath $fx.Bundles) -and $r.Text -notmatch 'BUNDLED') "code=$($r.Code) $($r.Text)"
        Check 'A4 -Auto: exit 1 (a stray remains), status aligned with stray_count = number of STRAY lines' ($r.Code -eq 1 -and $null -ne $st -and $st.result -ceq 'aligned' -and $st.stray_count -eq (Lines $r 'STRAY ').Count -and $st.stray_count -gt 0) "status=$($st | ConvertTo-Json -Compress)"
        # no STATO.json in the default dir: the sync itself runs, the cleanup is skipped with a NOTE (never exit 2 for the scheduled task)
        $fn = New-Fix 'a4n'
        MkBehind $fn
        MkMerged $fn 'topic/done'
        $r = RunSync $fn @('-Repo', $fn.Work, '-Auto')
        Check 'A4n -Auto without STATO.json in the default dir: pulls, NOTE cleanup skipped, merged stray kept' ($r.Text -match '(?m)^PULLED ' -and $r.Text -match 'NOTE auto: STATO.json not found' -and (LHas $fn 'topic/done')) "code=$($r.Code) $($r.Text)"
    }

    # ---------------------------------------------------------------- A5 hostile arguments, S-status unwritable status file
    if (Want 'A5') {
        $fx = New-Fix 'a5'
        MkBehind $fx
        MkMerged $fx 'topic/done'
        $before = SnapL $fx
        foreach ($a in @(@('-Auto', '-Push'), @('-Auto', '-Pull'), @('-Auto', '-Apply'), @('-Pull', '-Push'))) {
            $r = Std $fx $a
            Check ("A5 wrong combination '" + ($a -join ' ') + "' exits 2, nothing changed") ($r.Code -eq 2 -and (SnapL $fx) -ceq $before) "code=$($r.Code) $($r.Text)"
        }
        $r = RunSync $fx @('-Repo', $fx.Work, '-StatoDir', $fx.Stato, '-Auto', '-Auto')
        Check 'A5 duplicate -Auto is rejected, nothing changed' ($r.Code -ne 0 -and (SnapL $fx) -ceq $before) "code=$($r.Code)"
        $r = Std $fx @('-Auto', 'extra')
        Check 'A5 stray positional argument exits 2' ($r.Code -eq 2 -and (SnapL $fx) -ceq $before) "code=$($r.Code) $($r.Text)"
        $r = RunSync $fx @('-Repo', ('C:\' + ('a' * 300)), '-StatoDir', $fx.Stato, '-Auto')
        Check 'A5 very long -Repo exits 2' ($r.Code -eq 2) "code=$($r.Code) $($r.Text)"
        $r = RunSync $fx @('-Repo', ($fx.Work + '\..\work'), '-StatoDir', $fx.Stato, '-Auto')
        Check 'A5 path abuse (..) in -Repo exits 2, nothing changed' ($r.Code -eq 2 -and (SnapL $fx) -ceq $before) "code=$($r.Code) $($r.Text)"
    }
    if (Want 'S-status') {
        # same scenario with and without a blocked status file: identical exit code and identical result
        $blocks = [ordered]@{
            'a directory sits on the status path' = { param($fx) New-Item -ItemType Directory -Path (Join-Path $fx.Work '.git\sync-status.json') -Force | Out-Null }
            'a read-only status file'             = { param($fx) $f = Join-Path $fx.Work '.git\sync-status.json'; [IO.File]::WriteAllText($f, '{}', $utf8); (Get-Item -LiteralPath $f).IsReadOnly = $true }
        }
        $i = 0
        foreach ($k in $blocks.Keys) {
            $i++
            $free = New-Fix ("ss-free-$i"); MkBehind $free
            $blk = New-Fix ("ss-blk-$i"); MkBehind $blk
            & $blocks[$k] $blk
            $r0 = Std $free @('-Pull')
            $r1 = Std $blk @('-Pull')
            Check "S-status ($k): -Pull exit code and outcome equal to the run without the problem" ($r1.Code -eq $r0.Code -and $r1.Code -eq 0 -and (Sha $blk.Work 'refs/heads/main') -ceq (OSha $blk) -and $r1.Text -match '(?m)^PULLED ') "free=$($r0.Code) blocked=$($r1.Code) $($r1.Text)"
            Check "S-status ($k): no temp file left behind" (@(Get-ChildItem -LiteralPath (Join-Path $blk.Work '.git') -Filter 'sync-status.*.tmp' -Force).Count -eq 0)
            $d0 = Std $free @(); $d1 = Std $blk @()
            Check "S-status ($k): read-only default run, same exit code" ($d0.Code -eq $d1.Code) "free=$($d0.Code) blocked=$($d1.Code)"
            $e0 = New-Fix ("ss-err-free-$i"); $e1 = New-Fix ("ss-err-blk-$i"); & $blocks[$k] $e1
            $noGl = (($env:PATH -split ';') | Where-Object { $_ -and -not (Test-Path -LiteralPath (Join-Path $_ 'gitleaks.exe') -ErrorAction SilentlyContinue) }) -join ';'
            $x0 = Std $e0 @('-Push') @{ PATH = $noGl }; $x1 = Std $e1 @('-Push') @{ PATH = $noGl }
            Check "S-status ($k): an error exit (gitleaks missing, 11) keeps its code" ($x0.Code -eq 11 -and $x1.Code -eq 11) "free=$($x0.Code) blocked=$($x1.Code)"
        }
    }
    if (Want 'D1') {
        # production default: no switch stays read-only even when origin is ahead, and still leaves a status file
        $fx = New-Fix 'd1'
        MkBehind $fx
        $before = SnapL $fx
        $r = Std $fx
        $st = St $fx
        Check 'D1 default (no switch), behind: nothing pulled, files and local refs identical, exit 1' ($r.Code -eq 1 -and (SnapL $fx) -ceq $before -and $r.Text -match 'SYNC main ahead 0 behind 1 ' -and (Lines $r 'PULLED ').Count -eq 0) "code=$($r.Code) $($r.Text)"
        Check 'D1 default run writes the status file with mode read-only and the real counts' ($null -ne $st -and $st.mode -ceq 'read-only' -and $st.behind -eq 1 -and $st.ahead -eq 0 -and $st.action -ceq 'none') "status=$($st | ConvertTo-Json -Compress)"
        $fy = New-Fix 'd1y'
        $r = Std $fy
        Check 'D1 default, aligned: exit 0, status aligned' ($r.Code -eq 0 -and (StOk (St $fy) 'read-only' 'aligned')) "code=$($r.Code) $($r.Text)"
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
