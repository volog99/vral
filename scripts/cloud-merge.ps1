<#
.SYNOPSIS
  Deterministic (zero AI) merge of a finished cloud branch task/CLOUD-* into local main, with gate, secret scan and a
  publication through a pull request (SYNC3: origin/main is protected). Also -SyncOnly: publish local main commits that origin/main lacks.

.DESCRIPTION
  Merge mode (-Branch task/CLOUD-Cn):
    1. refuse (exit 2) unless the name matches ^task/CLOUD-[A-Za-z0-9._-]+$, the tree is clean and the current branch is main
    2. git fetch origin --prune; origin/<Branch> must exist; origin/main must be an ancestor of local main (else DIVERGED, exit 3)
    3. git merge --no-ff origin/<Branch>; on conflict git merge --abort and exit 2
    4. verify.ps1 -Stage build, then -Stage fast -NoRestore; gitleaks detect --log-opts=origin/main..HEAD
       any failure -> exit 1 and the merge made by THIS run is undone with git reset --keep <pre-merge HEAD>
       (only while HEAD is still our merge commit and nothing was pushed; local edits made meanwhile are never discarded)
       gitleaks config: the pre-merge .gitleaks.toml (or built-in defaults), never the merged tree; no .gitleaksignore of the merged tree applies
    5. scripts/publish-main-pr.ps1 -Sha <merge commit> (never `git push origin main`): plain push of `publish/main-<sha12>` plus a PR with
       auto-merge, or `PR NEEDED <compare URL>` without gh; origin/main moves only when the PR is merged
    6. only with -DeleteBranch and only after a successful publish: leased delete of origin/<Branch> (lease on the merged tip,
       a push that landed after the fetch keeps the branch, exit 1) and then the local branch
  GATE3: from just before the merge to the exit, merge mode holds <git-common-dir>/ryzhuk-close-task.lock (pid inside), the lock close-task takes: the idle gate
  bot skips while it is held by a live pid and close-task refuses to run beside it (exit 2, nothing merged). A dead holder's lock is taken over.
  -SyncOnly: fetch; origin/main has commits missing locally -> DIVERGED (exit 3), nothing touched; local main ahead ->
  gitleaks over origin/main..main, then publish through the helper; equal -> nothing to do.
  Output lines: MERGED <hash> / GATE ok / LEAKS none / PUBLISHED pr <hash> <PR line> / DELETED <branch>. Exit: 0 ok, 1 check failed, 2 usage/refused/conflict, 3 diverged.

.EXAMPLE
  powershell -NoProfile -File scripts/cloud-merge.ps1 -Branch task/CLOUD-C2 -DeleteBranch
  powershell -NoProfile -File scripts/cloud-merge.ps1 -SyncOnly
#>
param(
    [string]$Branch = '',
    [switch]$SyncOnly,
    [switch]$DeleteBranch,
    [string]$RepoPath = '',
    [string]$VerifyScript = '',
    [string]$GitleaksCmd = 'gitleaks'
)

$ErrorActionPreference = 'Stop'
$env:GIT_TERMINAL_PROMPT = '0'
if (-not $RepoPath) { $RepoPath = Split-Path $PSScriptRoot -Parent }
if (-not $VerifyScript) { $VerifyScript = Join-Path $PSScriptRoot 'verify.ps1' }
$mainName = 'main'
$remote = 'origin'
$script:gitCode = 0
$publishHelper = Join-Path $PSScriptRoot 'publish-main-pr.ps1'

$script:lockPath = ''

# GATE3: the merge phase (merge, build/fast, scan, push) holds <git-common-dir>/ryzhuk-close-task.lock, the same lock close-task takes: the idle gate
# bot (gate_idle.py) skips while it is held by a live pid, and close-task refuses to run beside it. Released on every exit path.
function Release-Lock {
    if ($script:lockPath) {
        try { if (Test-Path -LiteralPath $script:lockPath) { Remove-Item -LiteralPath $script:lockPath -Force } } catch { }
        $script:lockPath = ''
    }
}

function Stop-With([int]$code, [string]$line) {
    Write-Output $line
    Release-Lock
    exit $code
}

function Enter-MergeLock {
    $cd = (Invoke-Repo @('rev-parse', '--git-common-dir') | Select-Object -First 1)
    if ($script:gitCode -ne 0 -or -not $cd) { Stop-With 2 'REFUSE cannot find the git common dir (fail closed, nothing merged)' }
    if (-not [IO.Path]::IsPathRooted($cd)) { $cd = Join-Path $RepoPath $cd }
    $lock = Join-Path $cd 'ryzhuk-close-task.lock'
    for ($i = 0; $i -lt 2; $i++) {
        try {
            $fs = [IO.File]::Open($lock, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
            try { $b = [Text.Encoding]::ASCII.GetBytes([string]$PID); $fs.Write($b, 0, $b.Length) } finally { $fs.Dispose() }
            $script:lockPath = $lock
            return
        }
        catch [IO.IOException] { }
        $holder = 0; $fresh = $true
        try {
            [void][int]::TryParse(([IO.File]::ReadAllText($lock, [Text.Encoding]::ASCII)).Trim(), [ref]$holder)
            $fresh = (([DateTime]::UtcNow - [IO.File]::GetLastWriteTimeUtc($lock)).TotalSeconds -lt 120)
        }
        catch { $holder = 0; $fresh = $true }
        $alive = $false
        if ($holder -gt 0) { $alive = [bool](Get-Process -Id $holder -ErrorAction SilentlyContinue) }
        if ($alive -or ($holder -le 0 -and $fresh)) { Stop-With 2 "REFUSE another close-task or cloud-merge run (pid $holder) holds $lock; nothing merged" }
        try { Remove-Item -LiteralPath $lock -Force } catch { Stop-With 2 "REFUSE stale merge lock cannot be removed: $lock" }
    }
    Stop-With 2 'REFUSE cannot take the merge lock; nothing merged'
}

function Invoke-Repo([string[]]$gitArgs) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $out = @(& git -C $RepoPath @gitArgs 2>&1 | ForEach-Object { "$_" }) }
    finally { $ErrorActionPreference = $prev }
    $script:gitCode = $LASTEXITCODE
    return $out
}

# Runs an external check command; a .ps1 is run through powershell -File. Returns exit code and the captured lines.
function Invoke-Step([string]$exe, [string[]]$stepArgs) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        if ($exe -like '*.ps1') { $out = @(& powershell -NoProfile -File $exe @stepArgs 2>&1 | ForEach-Object { "$_" }) }
        else { $out = @(& $exe @stepArgs 2>&1 | ForEach-Object { "$_" }) }
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $prev }
    return [pscustomobject]@{ Code = $code; Lines = $out }
}

# SYNC3: the scanned tip goes out as a PR (publish/main-<sha12> + PR with auto-merge), never as a direct push of main.
function Publish-Main([string]$sha) {
    $rp = (Resolve-Path -LiteralPath $RepoPath).ProviderPath
    return (Invoke-Step $publishHelper @('-Repo', $rp, '-Sha', $sha))
}
function Get-PubLine($pub, [switch]$Failure) {
    $l = if ($Failure) { $pub.Lines | Select-Object -Last 1 } else { $pub.Lines | Where-Object { $_ -match '^(PR|NOTE) ' } | Select-Object -Last 1 }
    $t = ([string]$l) -replace '[\x00-\x1f\x7f]', ' '
    if ($t.Length -gt 200) { $t = $t.Substring(0, 200) }
    return $t
}

# The scan config is NEVER read from the working tree (a cloud branch controls the merged tree): it is taken from <configRef>
# (the pre-merge commit, or origin/main for -SyncOnly); without a .gitleaks.toml there the built-in default rules apply.
# gitleaks always honors <source>/.gitleaksignore (measured with 8.30.1, also with --gitleaks-ignore-path elsewhere), so the scan
# runs on a throwaway `git clone --no-checkout` (history only, no working-tree files): no branch-supplied .gitleaksignore or
# .gitleaks.toml exists there. The range is given as commit ids (base..tip) resolved in the real repository.
function Test-Leaks([string]$base, [string]$tip, [string]$configRef) {
    $dir = Join-Path ([IO.Path]::GetTempPath()) ('ryzhuk-cm-gl-' + [Guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
        $clone = Join-Path $dir 'scan'
        $cfg = Join-Path $dir 'gitleaks.toml'
        $text = "[extend]`nuseDefault = true`n"
        Invoke-Repo @('cat-file', '-e', "${configRef}:.gitleaks.toml") | Out-Null
        if ($script:gitCode -eq 0) {
            $prevEnc = [Console]::OutputEncoding
            try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false) } catch { }
            $lines = Invoke-Repo @('show', "${configRef}:.gitleaks.toml")
            $showCode = $script:gitCode
            try { [Console]::OutputEncoding = $prevEnc } catch { }
            if ($showCode -ne 0) { Write-Host 'LEAKS error: cannot read the pre-merge .gitleaks.toml'; return $false }
            $text = ($lines -join "`n") + "`n"
        }
        [IO.File]::WriteAllText($cfg, $text, (New-Object Text.UTF8Encoding($false)))
        Invoke-Repo @('clone', '--quiet', '--no-checkout', '--', $RepoPath, $clone) | Out-Null
        if ($script:gitCode -ne 0) { Write-Host 'LEAKS error: cannot create the scan clone'; return $false }
        $r = Invoke-Step $GitleaksCmd @('detect', '--source', $clone, "--log-opts=$base..$tip", '--config', $cfg, '--no-banner', '--redact')
        if ($r.Code -ne 0) {
            Write-Host "LEAKS found-or-error (gitleaks exit $($r.Code))"
            $r.Lines | Select-Object -Last 8 | ForEach-Object { Write-Host "  $_" }
            return $false
        }
        Write-Host 'LEAKS none'
        return $true
    }
    finally { if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue } }
}

# Deletes origin/<Branch> only if it still points at the tip that was merged or inspected (leased delete: a push that landed
# after the fetch keeps the branch).
function Remove-OriginBranch([string]$tip) {
    Invoke-Repo @('push', "--force-with-lease=refs/heads/${Branch}:$tip", $remote, ":refs/heads/$Branch") | Out-Null
    if ($script:gitCode -ne 0) { Stop-With 1 "DELETE refused: $remote/$Branch moved or vanished since the merge (lease); branch kept" }
    Write-Output "DELETED $remote/$Branch"
    $null = Invoke-Repo @('branch', '-d', $Branch)
    if ($script:gitCode -eq 0) { Write-Output "DELETED $Branch" }
}

function Undo-Merge([string]$preHead, [string]$mergeHead) {
    $now = (Invoke-Repo @('rev-parse', 'HEAD') | Select-Object -First 1)
    if ($now -eq $mergeHead) {
        # --keep: local edits made during the gate survive; if they overlap files of the merge git refuses instead of discarding them.
        Invoke-Repo @('reset', '--keep', $preHead) | Out-Null
        if ($script:gitCode -eq 0) { Write-Output "UNDONE reset to $($preHead.Substring(0, 7)) (local edits kept)" }
        else { Write-Output 'UNDO FAILED: local edits overlap the merged files, merge kept locally and NOT pushed, resolve by hand' }
    }
    else { Write-Output 'UNDO SKIPPED: HEAD is no longer the merge made by this run' }
}

# ---- argument validation (all refusals happen before any repository change)
if ($SyncOnly -and $Branch) { Stop-With 2 'USAGE -SyncOnly and -Branch are mutually exclusive' }
if (-not $SyncOnly -and -not $Branch) { Stop-With 2 'USAGE need -Branch task/CLOUD-<id> or -SyncOnly' }
if ($DeleteBranch -and $SyncOnly) { Stop-With 2 'USAGE -DeleteBranch needs -Branch' }
if (-not $SyncOnly) {
    if ($Branch.Length -gt 100 -or $Branch -cnotmatch '^task/CLOUD-[A-Za-z0-9._-]+$' -or $Branch.Contains('..') -or $Branch.EndsWith('.') -or $Branch.EndsWith('.lock')) {
        Stop-With 2 'REFUSE branch name must match ^task/CLOUD-[A-Za-z0-9._-]+$ (max 100 chars)'
    }
}
if (-not (Test-Path -LiteralPath $RepoPath -PathType Container)) { Stop-With 2 "USAGE repo path not found: $RepoPath" }
if (-not (Get-Command git -ErrorAction SilentlyContinue)) { Stop-With 2 'USAGE git not found' }
$top = Invoke-Repo @('rev-parse', '--show-toplevel')
if ($script:gitCode -ne 0) { Stop-With 2 "USAGE not a git repository: $RepoPath" }
if (-not $SyncOnly -and -not (Test-Path -LiteralPath $VerifyScript -PathType Leaf)) { Stop-With 2 "USAGE verify script not found: $VerifyScript" }
if (-not (Get-Command $GitleaksCmd -ErrorAction SilentlyContinue)) { Stop-With 2 "USAGE gitleaks command not found: $GitleaksCmd (fail closed, nothing merged)" }
if (-not (Test-Path -LiteralPath $publishHelper -PathType Leaf)) { Stop-With 2 'USAGE scripts/publish-main-pr.ps1 not found (fail closed, nothing merged)' }

$cur = (Invoke-Repo @('symbolic-ref', '--short', '-q', 'HEAD') | Select-Object -First 1)
if (-not $SyncOnly) {
    if ($cur -ne $mainName) { Stop-With 2 "REFUSE not on $mainName (current: $cur)" }
    $dirty = @(Invoke-Repo @('status', '--porcelain'))
    if ($script:gitCode -ne 0) { Stop-With 2 'REFUSE git status failed' }
    if ($dirty.Count -gt 0 -and $dirty[0]) { Stop-With 2 "REFUSE working tree is dirty ($($dirty.Count) entries)" }
}

# ---- fetch and compare with origin/main
Invoke-Repo @('fetch', $remote, '--prune') | Out-Null
if ($script:gitCode -ne 0) { Stop-With 1 'FETCH failed' }
Invoke-Repo @('rev-parse', '--verify', '--quiet', "refs/remotes/$remote/$mainName") | Out-Null
if ($script:gitCode -ne 0) { Stop-With 2 "REFUSE $remote/$mainName does not exist" }
Invoke-Repo @('rev-parse', '--verify', '--quiet', "refs/heads/$mainName") | Out-Null
if ($script:gitCode -ne 0) { Stop-With 2 "REFUSE local $mainName does not exist" }
$behind = [int](Invoke-Repo @('rev-list', '--count', "$mainName..$remote/$mainName") | Select-Object -First 1)
$ahead = [int](Invoke-Repo @('rev-list', '--count', "$remote/$mainName..$mainName") | Select-Object -First 1)
if ($behind -gt 0) { Stop-With 3 "DIVERGED $remote/$mainName has $behind commit(s) not in local $mainName (local ahead $ahead); nothing touched" }

# ---- SyncOnly
if ($SyncOnly) {
    if ($ahead -eq 0) { Stop-With 0 'SYNC up to date' }
    $syncBase = (Invoke-Repo @('rev-parse', "refs/remotes/$remote/$mainName") | Select-Object -First 1)
    $syncTip = (Invoke-Repo @('rev-parse', "refs/heads/$mainName") | Select-Object -First 1)
    if (-not (Test-Leaks $syncBase $syncTip $syncBase)) { Stop-With 1 'SYNC refused: secret scan failed, nothing pushed' }
    $pub = Publish-Main $syncTip
    if ($pub.Code -ne 0) { Stop-With 1 ("PUBLISH failed (nothing forced): " + (Get-PubLine $pub -Failure)) }
    Stop-With 0 ("PUBLISHED pr " + $syncTip.Substring(0, 7) + " " + (Get-PubLine $pub))
}

# ---- merge mode
$ref = "refs/remotes/$remote/$Branch"
Invoke-Repo @('rev-parse', '--verify', '--quiet', $ref) | Out-Null
if ($script:gitCode -ne 0) { Stop-With 2 "REFUSE $remote/$Branch does not exist" }

Invoke-Repo @('merge-base', '--is-ancestor', $ref, "refs/heads/$mainName") | Out-Null
if ($script:gitCode -eq 0) {
    Write-Output "ALREADY MERGED $Branch is contained in local $mainName"
    if ($ahead -gt 0) { Stop-With 0 "NOTE local $mainName is ahead of $remote/$mainName by $ahead; run -SyncOnly to push" }
    if ($DeleteBranch) { Remove-OriginBranch (Invoke-Repo @('rev-parse', $ref) | Select-Object -First 1) }
    exit 0
}

Enter-MergeLock
$preHead = (Invoke-Repo @('rev-parse', 'HEAD') | Select-Object -First 1)
$branchTip = (Invoke-Repo @('rev-parse', $ref) | Select-Object -First 1)
$mergeOut = Invoke-Repo @('merge', '--no-ff', '--no-edit', '-m', "Merge $remote/${Branch}: cloud-merge", $ref)
if ($script:gitCode -ne 0) {
    Invoke-Repo @('rev-parse', '-q', '--verify', 'MERGE_HEAD') | Out-Null
    if ($script:gitCode -eq 0) { Invoke-Repo @('merge', '--abort') | Out-Null }
    Write-Output "CONFLICT merge of $remote/$Branch aborted, main untouched"
    $mergeOut | Select-Object -Last 4 | ForEach-Object { Write-Output "  $_" }
    Release-Lock
    exit 2
}
$mergeHead = (Invoke-Repo @('rev-parse', 'HEAD') | Select-Object -First 1)
Write-Output ("MERGED " + $mergeHead.Substring(0, 7))

foreach ($stage in @(@('-Stage', 'build'), @('-Stage', 'fast', '-NoRestore'))) {
    $g = Invoke-Step $VerifyScript $stage
    if ($g.Code -ne 0) {
        Write-Output "GATE FAIL ($($stage -join ' ')) exit $($g.Code)"
        $g.Lines | Select-Object -Last 8 | ForEach-Object { Write-Output "  $_" }
        Undo-Merge $preHead $mergeHead
        Release-Lock
        exit 1
    }
}
Write-Output 'GATE ok'

$baseSha = (Invoke-Repo @('rev-parse', "refs/remotes/$remote/$mainName") | Select-Object -First 1)
if (-not (Test-Leaks $baseSha $mergeHead $preHead)) {
    Undo-Merge $preHead $mergeHead
    Release-Lock
    exit 1
}

$pub = Publish-Main $mergeHead
if ($pub.Code -ne 0) {
    Write-Output "PUBLISH failed (nothing forced, merge kept locally, re-run -SyncOnly later): $(Get-PubLine $pub -Failure)"
    Release-Lock
    exit 1
}
Write-Output ("PUBLISHED pr " + $mergeHead.Substring(0, 7) + " " + (Get-PubLine $pub))

if ($DeleteBranch) { Remove-OriginBranch $branchTip }
Release-Lock
exit 0
