<#
.SYNOPSIS
  Self-test of PROC-AUTO1-C: scripts/close-task.ps1 resolves "STOP 1: git branch -d failed" itself when the task branch is an ancestor of
  main, and removes locked worktrees of merged branches whose lock names a dead pid (a live pid is left alone).
  Works only on THROWAWAY git repos under %TEMP% (real close-task.ps1 against a fixture repo, stub verify/gitleaks/ledger/stato tools,
  fake USERPROFILE); never touches the real repo, data dir or other worktrees. Processes it starts are the only ones it kills.
  Prints PASS/FAIL per case, ends with ALL PASS (exit 0) or FAILED n (exit 1).
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$closeTask = Join-Path $scripts 'close-task.ps1'
$gateSummary = Join-Path $scripts 'gate-summary.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-stop1-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$fakeHome = Join-Path $tmp 'home'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$script:fails = 0
$script:started = @()
$e9 = [string][char]0xE9; $u9 = [string][char]0xFC

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Quote-Arg([string]$a) {
    if ($a -eq '') { return '""' }
    $s = [regex]::Replace($a, '(\\*)"', '$1$1\"')
    $s = [regex]::Replace($s, '(\\+)\z', '$1$1')
    return '"' + $s + '"'
}
function Run([string]$file, [string[]]$a, [hashtable]$env2) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = 'powershell.exe'
    $psi.Arguments = (@('-NoProfile', '-File', $file) + @($a) | ForEach-Object { if ($_ -like '-*' -and $_ -notlike '* *' -and $_ -ne '') { $_ } else { Quote-Arg $_ } }) -join ' '
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.CreateNoWindow = $true
    $oem = [Text.Encoding]::GetEncoding([int](Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Nls\CodePage' -Name OEMCP).OEMCP)
    $psi.StandardOutputEncoding = $oem; $psi.StandardErrorEncoding = $oem
    $psi.EnvironmentVariables['USERPROFILE'] = $fakeHome
    foreach ($k in $env2.Keys) { $psi.EnvironmentVariables[[string]$k] = [string]$env2[$k] }
    $proc = [Diagnostics.Process]::Start($psi)
    $o = $proc.StandardOutput.ReadToEndAsync(); $e = $proc.StandardError.ReadToEndAsync()
    if (-not $proc.WaitForExit(240000)) { try { $proc.Kill() } catch { }; $code = -999 } else { $code = $proc.ExitCode }
    $out = @($o.Result -split '\r?\n' | Where-Object { $_ -ne '' }); $err = @($e.Result -split '\r?\n' | Where-Object { $_ -ne '' })
    $proc.Dispose()
    [pscustomobject]@{ Code = $code; Out = $out; Text = (($out + $err) -join "`n") }
}
function G([string]$dir, [string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $o = @(& git -C $dir @a 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE
    $ErrorActionPreference = $p
    [pscustomobject]@{ Code = $code; Out = $o }
}
function First([object]$r) { $r.Out | Select-Object -First 1 }
# SYNC3: -Push publishes through publish-main-pr.ps1, which uses gh when it finds one: the real gh must never be reached by a test
function NoGh([string]$path) {
    return ((($path -split ';') | Where-Object { $_ -and ($_.StartsWith($tmp, [StringComparison]::OrdinalIgnoreCase) -or -not ((Test-Path -LiteralPath (Join-Path $_ 'gh.exe') -ErrorAction SilentlyContinue) -or (Test-Path -LiteralPath (Join-Path $_ 'gh.cmd') -ErrorAction SilentlyContinue) -or (Test-Path -LiteralPath (Join-Path $_ 'gh.bat') -ErrorAction SilentlyContinue))) }) -join ';')
}
function Put([string]$path, [string]$text) { [IO.File]::WriteAllText($path, $text, $utf8) }

$stubVerify = @(
    'param([switch]$SkipIfGated)',
    '$dir = $env:CLOSE_STUB_LOGDIR',
    'if ($env:CLOSE_STUB_MOVE_WT) { & git -C $env:CLOSE_STUB_MOVE_WT -c user.name=selftest -c user.email=selftest@example.invalid commit -q --allow-empty -m moved-after-scan }',
    '$log = Join-Path $dir (''ryzhuk-verify-stub-'' + [Guid]::NewGuid().ToString(''N'').Substring(0, 6) + ''.log'')',
    'Set-Content -LiteralPath $log -Value ''Passed!  - Failed:     0, Passed:    10, Skipped:     0, Total:    10''',
    'Write-Output "Full log: $log"',
    'exit 0') -join "`n"
$stubStatus = "if (`$args -contains '-Check') { exit 0 }`nexit 0`n"
$stubPy = "import sys`nprint('{`"stato`": `"gate`"}')`n"

# Fixture: main repo (+ optional bare origin), task worktree with one commit. Upstream: none | origin (tracking ref BEHIND the branch tip,
# which makes `git branch -d` refuse even though main contains the branch) | local (a local branch at the base commit is the upstream).
function New-Fx([string]$name, [string]$repoDir = 'repo', [string]$wtName = 'wt', [string]$branch = 'task/CT1-demo', [bool]$origin = $true, [string]$upstream = 'none', [string]$toolMarker = '') {
    $root = Join-Path $tmp "c-$name"
    $fx = @{ Root = $root; Repo = (Join-Path $root $repoDir); Wt = ''; Branch = $branch; Remote = (Join-Path $root 'remote.git'); Review = (Join-Path $root 'review.md')
        Ledger = (Join-Path $root 'ledger.md'); Audit = (Join-Path $root 'close-task.log'); StatoDir = (Join-Path $root 'stato'); Py = (Join-Path $root 'stub.py')
        GlDir = (Join-Path $root 'gl'); LogDir = (Join-Path $root 'logs') }
    New-Item -ItemType Directory -Force -Path $fx.Repo, (Join-Path $fx.Repo 'scripts'), $fx.GlDir, $fx.LogDir, $fx.StatoDir | Out-Null
    $r = $fx.Repo
    [void](G $r @('init', '-q', '-b', 'main')); [void](G $r @('config', 'user.name', 'selftest')); [void](G $r @('config', 'user.email', 'selftest@example.invalid')); [void](G $r @('config', 'core.autocrlf', 'false'))
    Add-Content -LiteralPath (Join-Path $r '.git/info/exclude') -Value '.claude/'
    $v = $stubVerify; $st = $stubStatus
    if ($toolMarker) {   # repo-pin cases: this repo's verify/status stubs leave a marker file when they run
        $mark = "[IO.File]::AppendAllText('$toolMarker', 'ran')"
        $v = $v.Replace('param([switch]$SkipIfGated)', "param([switch]`$SkipIfGated)`n$mark"); $st = "$mark`n$st"
    }
    Put (Join-Path $r 'a.txt') "a`n"; Put (Join-Path $r 'scripts/verify.ps1') $v; Put (Join-Path $r 'scripts/status.ps1') $st
    Copy-Item -LiteralPath $gateSummary -Destination (Join-Path $r 'scripts/gate-summary.ps1')
    [void](G $r @('add', '-A')); [void](G $r @('commit', '-q', '-m', 'base'))
    Put $fx.Review "APPROVED: no blocking findings.`n"; Put $fx.Ledger "# Ledger`n"; Put $fx.Py $stubPy
    Put (Join-Path $fx.GlDir 'gitleaks.cmd') "@echo off`r`nexit /b 0`r`n"
    if ($origin) {
        [void](G $root @('init', '-q', '--bare', '-b', 'main', $fx.Remote)); [void](G $r @('remote', 'add', 'origin', $fx.Remote)); [void](G $r @('push', '-q', 'origin', 'main'))
        [void](G $r @('fetch', '-q', 'origin'))
        # SYNC3: the publish helper needs a GitHub URL in remote.origin.url; insteadOf makes git talk to the local bare repo
        [void](G $r @('remote', 'set-url', 'origin', 'https://github.com/selftest/repo.git'))
        [void](G $r @('config', ('url.' + ($fx.Remote -replace '\\', '/') + '.insteadOf'), 'https://github.com/selftest/repo.git'))
    }
    $fx.Wt = Join-Path $r ".claude/worktrees/$wtName"
    [void](G $r @('worktree', 'add', '-q', '-b', $branch, $fx.Wt))
    Put (Join-Path $fx.Wt 'c.txt') "c`n"; [void](G $fx.Wt @('add', '-A'))
    [void](G $fx.Wt @('-c', 'user.name=selftest', '-c', 'user.email=selftest@example.invalid', 'commit', '-q', '-m', 'task work'))
    if ($upstream -eq 'origin') {
        [void](G $r @('push', '-q', 'origin', "refs/heads/${branch}:refs/heads/$branch")); [void](G $r @('fetch', '-q', 'origin'))
        [void](G $r @('branch', '--set-upstream-to', "origin/$branch", $branch))
        Put (Join-Path $fx.Wt 'd.txt') "d`n"; [void](G $fx.Wt @('add', '-A'))
        [void](G $fx.Wt @('-c', 'user.name=selftest', '-c', 'user.email=selftest@example.invalid', 'commit', '-q', '-m', 'unpushed task work'))
    }
    elseif ($upstream -eq 'local') {
        [void](G $r @('branch', 'trk', 'main')); [void](G $r @('config', "branch.$branch.remote", '.')); [void](G $r @('config', "branch.$branch.merge", 'refs/heads/trk'))
    }
    return $fx
}
# PERMASK1FIX4: close-task refuses a -Repo other than its own repository, so each fixture runs a copy of the closer (and the helpers it
# loads from its own directory) placed in the fixture's .claude/ct (.claude/ is in the fixture's info/exclude: the tree stays clean).
function Copy-Closer([string]$dir) {
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    foreach ($f in 'close-task.ps1', 'scan-range-guard.ps1', 'publish-main-pr.ps1') { Copy-Item -LiteralPath (Join-Path $scripts $f) -Destination (Join-Path $dir $f) -Force }
    return (Join-Path $dir 'close-task.ps1')
}
function CtIn([string]$repo) {
    $ct = Join-Path $repo '.claude/ct/close-task.ps1'
    if (-not (Test-Path -LiteralPath $ct -PathType Leaf)) { $ct = Copy-Closer (Join-Path $repo '.claude/ct') }
    return $ct
}
function CRun($fx, [string[]]$a, [hashtable]$over = @{}, [string]$closer = '') {
    if (-not $closer) { $closer = CtIn $fx.Repo }
    $std = @('-Repo', $fx.Repo, '-Ledger', $fx.Ledger, '-AuditLog', $fx.Audit, '-LedgerEntry', $fx.Py, '-Stato', $fx.Py, '-StatoDir', $fx.StatoDir, '-LegacyMain')   # process v2 stage 3: the current close, explicitly
    $e = @{ RYZHUK_SELFTEST = '1'; PATH = ($fx.GlDir + ';' + $env:PATH); CLOSE_STUB_LOGDIR = $fx.LogDir }
    foreach ($k in $over.Keys) { $e[$k] = $over[$k] }
    $e['PATH'] = NoGh ([string]$e['PATH'])
    Run $closer ($std + $a) $e
}
function Ids($fx) { @('-Id', 'CT1', '-Reviews', $fx.Review) }
function Ref($fx, [string]$ref) { First (G $fx.Repo @('rev-parse', '--verify', '--quiet', $ref)) }
function Snap($fx) { ((G $fx.Repo @('for-each-ref', '--format=%(refname) %(objectname)')).Out -join '|') + '##' + ((G $fx.Repo @('worktree', 'list', '--porcelain')).Out -join '|') }
function Audit($fx) { if (Test-Path -LiteralPath $fx.Audit) { [IO.File]::ReadAllText($fx.Audit) } else { '' } }
function Cleaned($r) { @($r.Out | Where-Object { $_ -ceq 'OK branch cleaned (ancestor of main)' }).Count }
function Lock($fx, [string]$path, [string]$reason) { [void](G $fx.Repo @('worktree', 'lock', '--reason', $reason, $path)) }
function Is-Locked($fx, [string]$path) { $s = (G $fx.Repo @('worktree', 'list', '--porcelain')).Out; $cur = ''; foreach ($l in $s) { if ($l -like 'worktree *') { $cur = $l.Substring(9) } elseif ($l -like 'locked*' -and ([IO.Path]::GetFullPath($cur) -ieq [IO.Path]::GetFullPath($path))) { return $true } }; return $false }
function Dead-Pid { $p = Start-Process -FilePath 'cmd.exe' -ArgumentList '/c', 'exit 0' -WindowStyle Hidden -PassThru -Wait; return $p.Id }
function Live-Proc { $p = Start-Process -FilePath 'powershell.exe' -ArgumentList '-NoProfile', '-Command', 'Start-Sleep -Seconds 300' -WindowStyle Hidden -PassThru; $script:started += $p; return $p }
function Add-Wt($fx, [string]$branch, [string]$dir) { $p = Join-Path $fx.Repo ".claude/worktrees/$dir"; [void](G $fx.Repo @('worktree', 'add', '-q', '-b', $branch, $p, 'main')); return $p }

try {
    New-Item -ItemType Directory -Force -Path $tmp, $fakeHome | Out-Null
    $realWt = (G $scripts @('worktree', 'list', '--porcelain')).Out -join '|'

    # --- 1 ancestor-cleaned: non-ASCII + space path, origin with a stale tracking ref, branch merged but `branch -d` refuses
    $fx = New-Fx 'cleaned' ("r${e9}po ${u9}") ("wt-${u9}") 'task/CT1-demo' $true 'origin'
    $before = Ref $fx 'refs/heads/task/CT1-demo'
    $r = CRun $fx (Ids $fx)
    $parents = (First (G $fx.Repo @('rev-list', '--parents', '-n', '1', 'HEAD'))) -split ' '
    Check 'ancestor-cleaned: exit 0, one OK branch cleaned line, CLOSED' ($r.Code -eq 0 -and (Cleaned $r) -eq 1 -and ($r.Out | Select-Object -Last 1) -match '^CLOSED CT1 merge ') "code=$($r.Code) $($r.Text)"
    Check 'ancestor-cleaned: HEAD is the --no-ff merge of the branch tip, branch and worktree gone, branch config removed' ($parents.Count -eq 3 -and $parents[2] -eq $before -and -not (Ref $fx 'refs/heads/task/CT1-demo') -and -not (Test-Path -LiteralPath $fx.Wt) -and (@((G $fx.Repo @('config', '--get-regexp', '^branch\.task/CT1-demo')).Out).Count -eq 0)) ($parents -join ',')
    Check 'ancestor-cleaned: the deletion is audited' ((Audit $fx) -match '(?m) CT1 0 branch task/CT1-demo cleaned') (Audit $fx)

    # --- 2 not-ancestor-stop1: the branch gets a commit after the checks (during the gate): STOP 1 stays, the branch is untouched
    $fx = New-Fx 'notanc' 'repo' 'wt' 'task/CT1-demo' $true 'origin'
    $r = CRun $fx (Ids $fx) @{ CLOSE_STUB_MOVE_WT = $fx.Wt }
    $tip = Ref $fx 'refs/heads/task/CT1-demo'
    Check 'not-ancestor-stop1: exit 1, STOP 1 branch -d failed, no cleaned line' ($r.Code -eq 1 -and (@($r.Out | Where-Object { $_ -match '^STOP 1 .*branch -d failed' }).Count -eq 1) -and (Cleaned $r) -eq 0) "code=$($r.Code) $($r.Text)"
    Check 'not-ancestor-stop1: the branch with the unmerged commit still exists and main does not contain it; the failure is audited' ($tip -and ((G $fx.Repo @('merge-base', '--is-ancestor', $tip, 'main')).Code -eq 1) -and ((Audit $fx) -match '(?m) CT1 1 .*branch -d failed')) "tip=$tip"

    # --- 3 stale-lock-removed / live-lock-kept: own worktree locked by a dead pid; another merged worktree dead-locked; another live-locked
    $fx = New-Fx 'stale'
    $dead = Dead-Pid; $live = Live-Proc
    Lock $fx $fx.Wt "claude agent agent-1 (pid $dead)"
    $old = Add-Wt $fx 'task/OLD-1' 'old'; Lock $fx $old "claude agent agent-2 (pid $dead)"
    $keep = Add-Wt $fx 'task/LIVE-1' 'live'; Lock $fx $keep "claude agent agent-3 (pid $($live.Id))"
    $r = CRun $fx (Ids $fx)
    Check 'stale-lock-removed: own dead-pid lock released, worktree and branch removed, exit 0, CLOSED' ($r.Code -eq 0 -and -not (Test-Path -LiteralPath $fx.Wt) -and -not (Ref $fx 'refs/heads/task/CT1-demo') -and ($r.Out | Select-Object -Last 1) -match '^CLOSED CT1 ') "code=$($r.Code) $($r.Text)"
    Check 'stale-lock-removed: another merged worktree with a dead-pid lock removed too' (-not (Test-Path -LiteralPath $old)) $r.Text
    Check 'live-lock-kept: another worktree whose lock names a live pid is left, still locked' ((Test-Path -LiteralPath $keep) -and (Is-Locked $fx $keep)) $r.Text
    $fx = New-Fx 'livelock'
    Lock $fx $fx.Wt "claude agent agent-4 (pid $($live.Id))"
    $r = CRun $fx (Ids $fx)
    Check 'live-lock-kept: own worktree locked by a live pid: exit 1, STOP 1, worktree and branch kept and still locked' ($r.Code -eq 1 -and (@($r.Out | Where-Object { $_ -match '^STOP 1 ' }).Count -eq 1) -and (Test-Path -LiteralPath $fx.Wt) -and (Is-Locked $fx $fx.Wt) -and (Ref $fx 'refs/heads/task/CT1-demo')) "code=$($r.Code) $($r.Text)"
    foreach ($reason in 'pid 99999999999999999999 overflow', 'no pid named here', 'pid 0') {
        $fx = New-Fx "hostilelock-$($reason.Length)"
        Lock $fx $fx.Wt $reason
        $r = CRun $fx (Ids $fx)
        Check "lock-reason-hostile ($reason): fail closed, exit 1, worktree kept and locked" ($r.Code -eq 1 -and (Test-Path -LiteralPath $fx.Wt) -and (Is-Locked $fx $fx.Wt)) "code=$($r.Code) $($r.Text)"
    }

    # --- 4 odd-name: refused names change nothing; an odd but valid name (dots, underscore) is cleaned; no-origin repo (local upstream)
    $fx = New-Fx 'oddname'
    $before = Snap $fx
    foreach ($bad in 'task/x;calc', 'task/a b', 'task/..x', ('task/CT1-' + $e9), ('task/' + ('a' * 150)), 'task/CT1-demo.lock', 'main') {
        $r = CRun $fx @('-Id', 'CT1', '-Reviews', $fx.Review, '-Branch', $bad)
        Check "odd-name (hostile -Branch, length $($bad.Length)): exit 2, one STOP 2, nothing changed" ($r.Code -eq 2 -and (@($r.Out | Where-Object { $_ -match '^STOP 2 ' }).Count -eq 1) -and (Snap $fx) -eq $before) "code=$($r.Code) $($r.Text)"
    }
    $fx = New-Fx 'noorigin' 'repo' 'wt' 'task/CT1-v1.2_x-y' $false 'local'
    $r = CRun $fx (Ids $fx)
    Check 'no-origin: odd valid name cleaned without any remote, exit 0, not pushed' ($r.Code -eq 0 -and (Cleaned $r) -eq 1 -and ($r.Text -match '(?m)^not pushed') -and -not (Ref $fx 'refs/heads/task/CT1-v1.2_x-y') -and (@((G $fx.Repo @('remote')).Out).Count -eq 0)) "code=$($r.Code) $($r.Text)"
    $fx = New-Fx 'noorigin-push' 'repo' 'wt' 'task/CT1-demo' $false 'local'
    $before = Snap $fx
    $r = CRun $fx ((Ids $fx) + @('-Push'))
    Check 'no-origin: -Push without origin still refused before anything changes (exit 2)' ($r.Code -eq 2 -and (Snap $fx) -eq $before) "code=$($r.Code) $($r.Text)"
    $fx = New-Fx 'duplicate'
    $r1 = CRun $fx (Ids $fx); $r2 = CRun $fx (Ids $fx)
    Check 'duplicate: a second close of the same task is refused (exit 2, no branch)' ($r1.Code -eq 0 -and $r2.Code -eq 2) "r1=$($r1.Code) r2=$($r2.Code) $($r2.Text)"

    # --- 5 default-invocation (-Push, nothing wrong with -d): behaviour unchanged, no cleaned line; then -Push after a resolved STOP 1
    $fx = New-Fx 'default' 'repo' 'wt' 'task/CT1-demo' $true 'none'
    [void](G $fx.Repo @('push', '-q', 'origin', 'refs/heads/task/CT1-demo:refs/heads/task/CT1-demo'))
    $r = CRun $fx ((Ids $fx) + @('-Push'))
    Check 'default-invocation: -Push closes as before: CLOSED, PUBLISHED pr, DELETED origin branch, no cleaned line, publish branch == main, origin main unchanged' ($r.Code -eq 0 -and (Cleaned $r) -eq 0 -and ($r.Out | Where-Object { $_ -match '^PUBLISHED pr ' }) -and ($r.Out | Where-Object { $_ -ceq 'DELETED origin/task/CT1-demo' }) -and ((First (G $fx.Remote @('rev-parse', ('publish/main-' + (Ref $fx 'refs/heads/main').Substring(0, 12))))) -eq (Ref $fx 'refs/heads/main')) -and ((First (G $fx.Remote @('rev-parse', 'main'))) -ne (Ref $fx 'refs/heads/main')) -and -not (First (G $fx.Remote @('rev-parse', '--verify', '--quiet', 'refs/heads/task/CT1-demo')))) "code=$($r.Code) $($r.Text)"
    $fx = New-Fx 'pushclean' 'repo' 'wt' 'task/CT1-demo' $true 'origin'
    $r = CRun $fx ((Ids $fx) + @('-Push'))
    Check 'push-after-clean: STOP 1 resolved, then main published and the merged (older) origin branch deleted with a lease' ($r.Code -eq 0 -and (Cleaned $r) -eq 1 -and ($r.Out | Where-Object { $_ -match '^PUBLISHED pr ' }) -and ($r.Out | Where-Object { $_ -ceq 'DELETED origin/task/CT1-demo' }) -and -not (First (G $fx.Remote @('rev-parse', '--verify', '--quiet', 'refs/heads/task/CT1-demo')))) "code=$($r.Code) $($r.Text)"
    $fx = New-Fx 'pushkeep' 'repo' 'wt' 'task/CT1-demo' $true 'origin'
    $other = Join-Path $fx.Root 'other'
    [void](G $fx.Root @('clone', '-q', '--branch', 'task/CT1-demo', $fx.Remote, $other))
    Put (Join-Path $other 'z.txt') "z`n"; [void](G $other @('add', '-A')); [void](G $other @('-c', 'user.name=o', '-c', 'user.email=o@example.invalid', 'commit', '-q', '-m', 'foreign'))
    [void](G $other @('push', '-q', 'origin', 'task/CT1-demo'))
    $foreign = First (G $fx.Remote @('rev-parse', 'refs/heads/task/CT1-demo'))
    $r = CRun $fx ((Ids $fx) + @('-Push'))
    Check 'push-keeps-foreign: origin branch with a commit main lacks is NOT deleted (WARN, exit 0)' ($r.Code -eq 0 -and ($r.Text -match 'WARN remote branch kept') -and ((First (G $fx.Remote @('rev-parse', 'refs/heads/task/CT1-demo'))) -eq $foreign)) "code=$($r.Code) $($r.Text)"

    # --- 6 repo-pin (PERMASK1FIX4): the closer runs <Repo>/scripts/verify.ps1 and status.ps1 without a prompt, so -Repo must share the
    # git common dir of the repository holding the running close-task.ps1; no override
    $markB = Join-Path $tmp 'pin-b-tools-ran.txt'
    $fxA = New-Fx 'pin-a'
    $fxB = New-Fx 'pin-b' 'repo' 'wt' 'task/CT1-demo' $true 'none' $markB
    $before = Snap $fxB
    $r = CRun $fxB (Ids $fxB) @{} (CtIn $fxA.Repo)
    Check 'repo-pin-foreign: closer of repo A with -Repo B: exit 2, one STOP 2 -Repo is not this repository, B unchanged' ($r.Code -eq 2 -and (@($r.Out | Where-Object { $_ -match '^STOP 2 usage: -Repo is not this repository' }).Count -eq 1) -and (Snap $fxB) -eq $before) "code=$($r.Code) $($r.Text)"
    Check "repo-pin-foreign: B's scripts/verify.ps1 / status.ps1 never ran (no marker)" (-not (Test-Path -LiteralPath $markB)) $markB
    $r = CRun $fxB (Ids $fxB) @{ GIT_DIR = (Join-Path $fxB.Repo '.git'); GIT_COMMON_DIR = (Join-Path $fxB.Repo '.git'); GIT_WORK_TREE = $fxB.Repo } (CtIn $fxA.Repo)
    Check 'repo-pin-env: GIT_DIR/GIT_COMMON_DIR/GIT_WORK_TREE naming B do not satisfy the pin: exit 2, B unchanged, no marker' ($r.Code -eq 2 -and $r.Text -match 'STOP 2 usage: -Repo is not this repository' -and (Snap $fxB) -eq $before -and -not (Test-Path -LiteralPath $markB)) "code=$($r.Code) $($r.Text)"
    $r = CRun $fxB (Ids $fxB) @{} (Copy-Closer (Join-Path $tmp 'loose-closer'))
    Check 'repo-pin-loose-copy: a closer outside any repository: exit 2 -Repo is not this repository (fail closed), no marker' ($r.Code -eq 2 -and $r.Text -match 'STOP 2 usage: -Repo is not this repository' -and -not (Test-Path -LiteralPath $markB)) "code=$($r.Code) $($r.Text)"
    $r = CRun $fxA (Ids $fxA)
    Check 'repo-pin-own-main: -Repo = own main checkout passes the pin: exit 0, CLOSED' ($r.Code -eq 0 -and ($r.Out | Select-Object -Last 1) -match '^CLOSED CT1 ' -and -not ($r.Text -match 'not this repository')) "code=$($r.Code) $($r.Text)"
    $fxW = New-Fx 'pin-wt'
    $alt = $fxW.Clone(); $alt.Repo = $fxW.Wt
    $r = CRun $alt (Ids $fxW) @{} (CtIn $fxW.Repo)
    Check 'repo-pin-own-worktree: -Repo = a linked worktree of the same repository passes the pin (refused later as a linked worktree)' ($r.Code -eq 2 -and $r.Text -match 'STOP 2 usage: -Repo is a linked worktree' -and -not ($r.Text -match 'not this repository')) "code=$($r.Code) $($r.Text)"
    $fxC = New-Fx 'pin-case'
    $alt = $fxC.Clone(); $alt.Repo = $fxC.Repo.ToUpperInvariant()
    $r = CRun $alt (Ids $fxC) @{} (CtIn $fxC.Repo)
    Check 'repo-pin-case: -Repo spelled in another case passes the pin on Windows: exit 0, CLOSED' ($r.Code -eq 0 -and ($r.Out | Select-Object -Last 1) -match '^CLOSED CT1 ' -and -not ($r.Text -match 'not this repository')) "code=$($r.Code) $($r.Text)"

    Check 'the real repo worktrees were not touched'((((G $scripts @('worktree', 'list', '--porcelain')).Out) -join '|') -ceq $realWt)
}
finally {
    foreach ($p in $script:started) { try { if (-not $p.HasExited) { $p.Kill() } } catch { } }
    if (Test-Path -LiteralPath $tmp) { try { & cmd /c rmdir /s /q ('"' + $tmp + '"') 2>$null } catch { } }
}
if ($script:fails -gt 0) { Write-Output "FAILED $($script:fails)"; exit 1 }
Write-Output 'ALL PASS'
exit 0
