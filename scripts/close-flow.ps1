<#
.SYNOPSIS
  FLOW1: the mechanical tail of a task close in ONE command (no AI): finish a branch that is already merged into main
  (close-task STOP 4 "no commits ahead"), move the task to `chiusa`, then Pulitore + RAM extra + Postino.
.DESCRIPTION
  Run from the main checkout AFTER close-task.ps1 merged the branch (or after a hand merge). Steps, each printed:
    1. branch task/<Id>-* (if it still exists) must be an ancestor of main, else exit 1 (`NOT MERGED`: run close-task.ps1 first)
    2. merged branch left over: `verify.ps1 -SkipIfGated` on main (a dirty or ungated tree runs the full gate), then
       `cloud-merge.ps1 -SyncOnly` (push main), then `git worktree remove` (clean worktree only, no --force) and `git branch -d`
    3. `stato.py advance <Id> --to chiusa` (legal forward path only; already chiusa = fine)
    4. pulitore.py <Id> --apply, ram_extra.py --apply (RAM before/after), RAM baseline, postino.py --kind chiusa
       RAM baseline (RAMBASE1): `dotnet build-server shutdown` (graceful; a missing dotnet prints NOTE), `ram_trim.py --apply`,
       then ONE line `RAM BASELINE OK <free> MB >= <target> MB` or `RAM BASELINE LOW <free> MB < <target> MB` (LOW also lists
       the top 5 processes by working set as `  <name> <pid> <MB>`). Informational: it never fails the close and kills nothing itself.
  The main checkout must be on main and clean (exit 10). -DryRun prints what would run and changes nothing.
  -RamTargetMB is the free-RAM target of the baseline step: an integer 1..65536, default 3900 (the level with only the
  coordinator session running); anything else is exit 2. The test-only env RYZHUK_RAMBASE_FREE_MB injects the measured free MB (`unreadable` simulates a failed read).
  -Sessions names the tools dir (stato.py, pulitore.py, ram_extra.py, ram_trim.py, postino.py); it must be an existing rooted directory outside the repo.
  Exit 0 ok, 1 step failed / not merged, 2 usage, 10 main checkout not on main or dirty.
.EXAMPLE
  powershell -NoProfile -File scripts/close-flow.ps1 FLOW1 -Merge a1b2c3d
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)][string]$Id,
    [string]$Merge = '',
    [string]$Repo,
    [string]$Sessions,
    [string]$RamTargetMB = '3900',
    [switch]$SkipVerify,
    [switch]$SkipPush,
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
if (-not $Repo) { $Repo = Split-Path -Parent $PSScriptRoot }
if (-not $Sessions) { $Sessions = Join-Path $env:USERPROFILE '.claude\tools\sessions' }
function Die([int]$code, [string]$msg) { [Console]::Error.WriteLine("close-flow: $msg"); exit $code }
if ($Id -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$' -or $Id.Contains('..')) { Die 2 'invalid id' }
if ($Merge -and $Merge -notmatch '^[0-9a-f]{7,40}$') { Die 2 'invalid -Merge (hex sha)' }
if ($RamTargetMB -notmatch '^[0-9]{1,6}$' -or [int]$RamTargetMB -lt 1 -or [int]$RamTargetMB -gt 65536) { Die 2 'invalid -RamTargetMB (integer 1..65536)' }
$RamTargetMB = [int]$RamTargetMB
if (-not [IO.Path]::IsPathRooted($Sessions) -or -not (Test-Path -LiteralPath $Sessions -PathType Container)) { Die 2 "-Sessions is not a rooted existing directory" }
$py = (Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1)
if (-not $py) { Die 2 'python not on PATH' }
foreach ($f in 'stato.py', 'pulitore.py', 'ram_extra.py', 'ram_trim.py', 'postino.py') {
    if (-not (Test-Path -LiteralPath (Join-Path $Sessions $f) -PathType Leaf)) { Die 2 "missing $f in -Sessions" }
}

function GitOut { & git -C $Repo @args 2>&1 | ForEach-Object { "$_" } }
function GitRc { $null = & git -C $Repo @args 2>&1; $LASTEXITCODE }
$ErrorActionPreference = 'Continue'
# symbolic-ref prints the full ref: --abbrev-ref prints heads/main when a tag is also named main
$cur = (@(GitOut symbolic-ref -q HEAD) -join '') -replace '^refs/heads/', ''
if (-not $cur) { $cur = 'HEAD' }
if ($cur -ne 'main') { Die 10 "main checkout is on '$cur', not main" }
if (@(GitOut status --porcelain).Count -gt 0) { Die 10 'main checkout is dirty' }

function Step([string]$what, [scriptblock]$run) {
    if ($DryRun) { Write-Output "WOULD $what"; return }
    Write-Output "STEP $what"
    & $run
}
function Py([string]$script, [string[]]$a) { & $py.Source -I (Join-Path $Sessions $script) @a 2>&1 | ForEach-Object { Write-Host "  $_" }; $LASTEXITCODE }

# 0: proof of merge. A branch at the tip of main is also what a task not yet worked on looks like, so the task must be
# unita/chiusa in STATO, or -Merge must be a commit contained in main; otherwise nothing is cleaned and nothing advances.
$sj = & $py.Source -I (Join-Path $Sessions 'stato.py') get $Id 2>&1 | Out-String
if ($LASTEXITCODE -ne 0) { Die 1 "unknown task $Id in STATO" }
$proved = ($sj -match '"stato":\s*"(unita|chiusa)"')
if (-not $proved -and $Merge -and (GitRc merge-base --is-ancestor $Merge refs/heads/main) -eq 0) { $proved = $true }
if (-not $proved) { Die 1 "NO PROOF OF MERGE for ${Id}: state is not unita/chiusa and -Merge is missing or not in main" }

# 1+2: leftover merged branch
# matches exactly task/<Id> and task/<Id>-*, never another task whose id merely starts with this one (task/<Id>X)
$brRx = '^refs/heads/task/' + [regex]::Escape($Id) + '(-.*)?$'
# full refnames: %(refname:short) prints heads/task/... when a tag has the same short name, which would hide the branch
$refs = @(GitOut for-each-ref '--format=%(refname)' 'refs/heads/task/')
if ($LASTEXITCODE -ne 0) { Die 1 'for-each-ref failed' }
$branches = @($refs | Where-Object { $_ -cmatch $brRx })
if ($branches.Count -gt 1) { Die 1 "more than one branch task/$Id or task/$Id-*: resolve by hand" }
if ($branches.Count -eq 0 -and @(GitOut remote) -contains 'origin') {
    # no branch left means nothing pushes main any more: a merge that is still local must not be reported as closed
    # no Select-Object -First here: it stops the pipeline early and Windows PowerShell 5.1 then leaves $LASTEXITCODE at -1
    $ahead = @(GitOut rev-list --count 'refs/remotes/origin/main..refs/heads/main')
    $aheadRc = $LASTEXITCODE
    if ($aheadRc -ne 0 -or $ahead.Count -ne 1 -or $ahead[0] -notmatch '^[0-9]+$') { Die 1 'cannot compare main with origin/main (fetch origin first)' }
    if ([int]$ahead[0] -gt 0) { Die 1 "MAIN AHEAD $($ahead[0]) of origin/main: push it (scripts/cloud-merge.ps1 -SyncOnly) before close-flow" }
}
if ($branches.Count -eq 1) {
    $br = $branches[0].Substring('refs/heads/'.Length)
    # task/<Id>-<x> may be the branch of ANOTHER task whose id is <Id>-<x> (new-task.ps1 names branches task/<Id>-<Slug>):
    # never tear that one down; an unreadable id list fails closed
    $dashRest = $br.Substring(('task/' + $Id).Length)
    if ($dashRest.StartsWith('-')) {
        $ids = @(& $py.Source -I (Join-Path $Sessions 'stato.py') list 2>&1 | ForEach-Object { "$_" })
        $idsRc = $LASTEXITCODE
        $known = @($ids | ForEach-Object { if ($_ -match '^(\S+)(\s|$)') { $Matches[1] } })
        if ($idsRc -ne 0 -or $known -cnotcontains $Id) { Die 1 "cannot read task ids from STATO (refusing to close $Id with branch $br)" }
        foreach ($other in $known) {
            if ($other -ceq $Id -or -not $other.StartsWith("$Id-", [StringComparison]::OrdinalIgnoreCase)) { continue }
            $x = $other.Substring($Id.Length + 1)
            $tail = $dashRest.Substring(1)
            if ($tail.Equals($x, [StringComparison]::OrdinalIgnoreCase) -or $tail.StartsWith("$x-", [StringComparison]::OrdinalIgnoreCase)) {
                Die 1 "AMBIGUOUS BRANCH ${br}: also matches task $other (nothing removed, STATO not advanced)"
            }
        }
    }
    if ((GitRc merge-base --is-ancestor "refs/heads/$br" refs/heads/main) -ne 0) { Die 1 "NOT MERGED: $br is not contained in main (run scripts/close-task.ps1 first)" }
    Write-Output "ALREADY MERGED: $br is contained in main; finishing the remaining steps"
    if (-not $SkipVerify) {
        Step 'verify.ps1 -SkipIfGated on main' {
            $o = & powershell -NoProfile -File (Join-Path $Repo 'scripts/verify.ps1') -SkipIfGated 2>&1 | ForEach-Object { "$_" }
            $rc = $LASTEXITCODE
            $o | Select-Object -Last 6 | ForEach-Object { Write-Output "  $_" }
            if ($rc -ne 0) { Die 1 "verify exit $rc (gate red or RAM wait failed)" }
        }
    }
    if (-not $SkipPush) {
        Step 'cloud-merge.ps1 -SyncOnly (push main)' {
            $o = & powershell -NoProfile -File (Join-Path $Repo 'scripts/cloud-merge.ps1') -SyncOnly 2>&1 | ForEach-Object { "$_" }
            $rc = $LASTEXITCODE
            $o | Select-Object -Last 4 | ForEach-Object { Write-Output "  $_" }
            if ($rc -ne 0) { Die 1 "cloud-merge -SyncOnly exit $rc" }
        }
    }
    $wt = $null; $cand = $null
    foreach ($l in (GitOut worktree list --porcelain)) {
        if ($l -like 'worktree *') { $cand = $l.Substring(9) }
        elseif ($l -eq "branch refs/heads/$br") { $wt = $cand }
    }
    if ($wt -and ([IO.Path]::GetFullPath($wt).TrimEnd('\', '/') -ine [IO.Path]::GetFullPath($Repo).TrimEnd('\', '/'))) {
        Step "git worktree remove $wt" { GitOut worktree remove $wt | ForEach-Object { Write-Output "  $_" }; if ($LASTEXITCODE -ne 0) { Die 1 'worktree remove failed (dirty or locked): remove by hand' } }
    }
    Step "git branch -d $br" { GitOut branch -d $br | ForEach-Object { Write-Output "  $_" }; if ($LASTEXITCODE -ne 0) { Die 1 'branch -d refused' } }
}

# 3: state
if ($DryRun) { $o = & $py.Source -I (Join-Path $Sessions 'stato.py') advance $Id --to chiusa --dry-run 2>&1; Write-Output "WOULD $o" }
else {
    $a = @('advance', $Id, '--to', 'chiusa', '--note', 'close-flow')
    if ($Merge) { $a += @('--merge', $Merge) }
    $cur2 = & $py.Source -I (Join-Path $Sessions 'stato.py') get $Id 2>&1
    if ($cur2 -match '"stato":\s*"chiusa"') { Write-Output 'STATE already chiusa' }
    else { Write-Output "STEP stato.py advance $Id --to chiusa"; if ((Py 'stato.py' $a) -ne 0) { Die 1 'stato advance refused' } }
}

# 4: pulitore, RAM, postino
Step "pulitore.py $Id --apply" { $null = Py 'pulitore.py' @($Id, '--apply') }
Step 'ram_extra.py --apply' { $null = Py 'ram_extra.py' @('--apply') }
Step "ram baseline (target $RamTargetMB MB)" {
    $dn = (Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1)
    if (-not $dn) { Write-Output '  NOTE dotnet not on PATH: build-server shutdown skipped' }
    else {
        try {
            & $dn.Source @('build-server', 'shutdown') 2>&1 | ForEach-Object { Write-Host "  $_" }
            if ($LASTEXITCODE -ne 0) { Write-Output "  NOTE dotnet build-server shutdown exit $LASTEXITCODE (ignored)" }
        } catch { Write-Output "  NOTE dotnet build-server shutdown failed: $($_.Exception.Message) (ignored)" }
    }
    if ((Py 'ram_trim.py' @('--apply')) -ne 0) { Write-Output '  NOTE ram_trim.py --apply exit non-zero (ignored)' }
    $free = -1; $kb = $null
    if ($env:RYZHUK_RAMBASE_FREE_MB -match '^[0-9]{1,9}$') { $free = [long]$env:RYZHUK_RAMBASE_FREE_MB }
    elseif ($env:RYZHUK_RAMBASE_FREE_MB -eq 'unreadable') { $kb = $null }   # test-only seam: simulates a failed measurement
    else {
        try { $kb = (Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction Stop).FreePhysicalMemory } catch { $kb = $null }
    }
    if ($free -lt 0 -and $null -ne $kb -and [long]$kb -gt 0) { $free = [long]([math]::Floor([long]$kb / 1024)) }
    if ($free -lt 0) { Write-Output '  NOTE free RAM unreadable: baseline not measured' }
    elseif ($free -ge $RamTargetMB) { Write-Output "RAM BASELINE OK $free MB >= $RamTargetMB MB" }
    else {
        Write-Output "RAM BASELINE LOW $free MB < $RamTargetMB MB"
        Get-Process -ErrorAction SilentlyContinue | Sort-Object WorkingSet64 -Descending | Select-Object -First 5 |
            ForEach-Object { Write-Output ("  {0} {1} {2}" -f ($_.ProcessName -replace '\s', '_'), $_.Id, [int][math]::Round($_.WorkingSet64 / 1MB)) }
    }
}
Step 'postino.py --kind chiusa' { $null = Py 'postino.py' @('--kind', 'chiusa', '--text', ("Task $Id chiusa" + $(if ($Merge) { ", merge $Merge" } else { '' }))) }
Write-Output "CLOSE-FLOW OK $Id"
exit 0
