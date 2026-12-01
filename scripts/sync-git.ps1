#Requires -PSEdition Desktop
<#
.SYNOPSIS
  Keeps local `main` == `origin/main` with no stray branches (PROCESSO.md section 6, F7). No AI: deterministic.

.DESCRIPTION
  powershell -NoProfile -File scripts/sync-git.ps1 [-Repo <main checkout>] [-StatoDir <dir>] [-Apply] [-Push]
  Default (no switch) is READ-ONLY: `git fetch --prune origin` (remote-tracking refs only), then ONE summary line
    SYNC main ahead A behind B branches-local L branches-remote R worktrees W active ACT
  plus one `STRAY <ref> <reason>` line per stray ref (reason: merged | unmerged | invalid-name).
  Modes: [-Apply] [-Push] | -Pull [-Apply] | -Auto.
    exit 0   aligned and no stray ref
    exit 1   misaligned (ahead/behind), stray ref, or a refused/failed action (details in REFUSE / KEEP / STOP lines)
    exit 2   usage or unreadable input (bad -Repo/-StatoDir/-BundleDir, STATO.json unreadable, no origin, fetch failed, > 2000 refs)
    exit 11  gitleaks found something, failed, or is not on PATH (-Push only; fail closed, nothing changed)
  Stray = a local branch other than main (not the current one, not checked out in a worktree) or an origin branch other than main whose
  task id is not active in STATO.json. A branch `task/<Id>-*` or `claude/<Id>-*` (or equal to the task's recorded branch) is active when
  <Id> is lanciata, implementata, in_review, gate, or fallita with fewer than 2 retries (stato.py MAX_RETRIES). Names that do not match
  ^[A-Za-z0-9][A-Za-z0-9._/-]{0,99}$ (and git's own rules) are reported invalid-name and NEVER passed to any command.
  -Apply: a stray whose tip is an ancestor of main (local) / origin/main (remote) is deleted with `git branch -d` /
    `git push --delete` (remote leased on the verified tip); NEVER -D. A stray with unmerged work is first bundled OUTSIDE the repo
    (`git bundle create` into -BundleDir, default %USERPROFILE%\.claude\tools\sessions\bundles; never audits), `BUNDLED <ref> <path>`
    is printed and the branch is kept (exit 1). Needs the main checkout on main and no live close-task lock; the current branch and
    worktree-held branches are never touched. Without STATO.json (default dir) -Apply fails closed (exit 2).
  -Push: only when origin/main is an ancestor of main (fast-forward), the checkout is main and clean, and no close-task lock is live, gitleaks over
    origin/main..main (throwaway `git clone --no-checkout`, config read from ORIGIN's tree, never from the commits under scan) is clean;
    before gitleaks scripts/scan-range-guard.ps1 refuses (exit 11) a range that adds gitleaks' inline allow marker on any line or changes
    a `.gitleaks*` path (no override flag: the owner changes those files outside the scripts); a diff over 4 MB is refused too;
    then (SYNC3: origin/main is protected, a direct push is refused) it re-checks that main still equals the scanned SHA and no lock is live and
    runs scripts/publish-main-pr.ps1 -Sha <scanned sha>: a plain push of `<sha>:refs/heads/publish/main-<sha12>` plus a PR with auto-merge (or
    `PR NEEDED <compare URL>` without gh). Prints `PUBLISHED pr main <old>..<new> <PR line>`; exit 0 (ahead stays > 0 until the PR is merged and a
    later -Pull/-Auto fast-forwards main). An unmerged origin `publish/main-<12 hex>` branch is the pending PR, not a stray; once merged it is
    a merged stray and -Apply/-Auto deletes it.
  STATO.json: -StatoDir (default %USERPROFILE%\.claude\tools\sessions). Absent file = no active ids ONLY for the default dir and without
    -Apply; every other problem (given dir without the file, > 2 MB, NUL, bad UTF-8, malformed, bad shape/id) is exit 2.
  -Pull (SYNC2): only when main is strictly BEHIND origin/main (ahead 0, behind > 0), the checkout is on main and clean (no staged, unstaged or
    untracked-not-ignored change) and no close-task lock is live: `git merge --ff-only <origin/main sha>` (never reset, rebase or a merge commit),
    then main must equal that sha; prints `PULLED <old>..<new>`. Diverged (ahead > 0 and behind > 0): `STOP diverged ahead A behind B`, nothing
    changed, exit 1. Dirty / other branch / live lock: `REFUSE pull <reason>`, exit 1. Cannot be combined with -Push (exit 2).
  -Auto (SYNC2, for the scheduled task): behind only -> Pull; ahead only -> Push (same gitleaks path); diverged -> STOP (never auto-resolved);
    then -Apply for MERGED strays only (unmerged ones are only reported: no bundle, no delete). Without STATO.json in the default dir the
    stray cleanup is skipped with a NOTE (the sync itself still runs). Mutually exclusive with -Pull/-Push/-Apply (exit 2).
  -Pinned (SYNC2, set by the scheduled task only): this script is the pinned copy made by install-sync-task.ps1 (<LOCALAPPDATA>\RyzhukAssistantSync\
    <first 12 hex of sha256(sync-git.ps1)>\). At start, BEFORE anything else runs, it checks that sync-git.ps1, scan-range-guard.ps1 and publish-main-pr.ps1 next to it
    match pinned-manifest.json (and the folder name); any mismatch, missing or extra entry is `STOP 2 pinned copy modified`. The verified scan helper
    bytes are what gets dot-sourced (no second read); publish-main-pr.ps1 runs as a child process, so its hash is checked again right before
    the push (`REFUSE push: pinned publish helper modified`). Needs -Repo. The scheduled job therefore never runs code it pulled itself.
  Status file (every run once the repo is known): <git-common-dir>/sync-status.json, written atomically, UTF-8 without BOM:
    {timestamp, mode, ahead, behind, action, result (aligned|pulled|pushed|pending-pr|refused|diverged|error), reason, stray_count}
    A failure to write it never changes the exit code.
  Safety: every git/gitleaks call has an argument array (no command string), a timeout (-GitTimeoutSec, process tree killed) and an
  allowlisted environment (no secrets are inherited).
#>
[CmdletBinding(PositionalBinding = $false)]
param(
    [string]$Repo = '',
    [string]$StatoDir = '',
    [string]$BundleDir = '',
    [int]$GitTimeoutSec = 180,
    [switch]$Apply,
    [switch]$Push,
    [switch]$Pull,
    [switch]$Auto,
    [switch]$Pinned,
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest = @()
)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false) } catch { }
$utf8 = New-Object Text.UTF8Encoding($false)
$utf8Strict = New-Object Text.UTF8Encoding($false, $true)
$mainName = 'main'
$remote = 'origin'
$maxRefs = 2000
$maxStatoBytes = 2MB
$script:gitExe = ''
$script:repoPath = ''
$script:commonDir = ''
$home1 = if ($env:USERPROFILE) { $env:USERPROFILE } else { '' }
$sessionsDefault = if ($home1) { Join-Path $home1 '.claude\tools\sessions' } else { '' }
# the only variables a child process gets (no tokens, no GIT_* overrides): git needs the profile/system ones for credentials and sh hooks
$envAllow = @('PATH', 'PATHEXT', 'SystemRoot', 'SystemDrive', 'windir', 'ComSpec', 'USERPROFILE', 'HOMEDRIVE', 'HOMEPATH', 'APPDATA', 'LOCALAPPDATA',
    'ProgramData', 'ProgramFiles', 'ProgramFiles(x86)', 'ProgramW6432', 'CommonProgramFiles', 'TEMP', 'TMP', 'USERNAME', 'USERDOMAIN', 'COMPUTERNAME',
    'NUMBER_OF_PROCESSORS', 'PROCESSOR_ARCHITECTURE', 'OS')

# ---------------------------------------------------------------- helpers
function Clean-Text([string]$s, [int]$max) {
    if ($null -eq $s) { return '' }
    $t = [regex]::Replace($s, '[\x00-\x1f\x7f\u0085\u2028\u2029\ufeff]', '?')
    $t = [regex]::Replace($t, '(?i)\b(token|secret|password|passwd|api[_-]?key)(\s*[=:]\s*)\S+', '$1$2[REDACTED]')
    $t = [regex]::Replace($t, '\b(?:sk|ghp|gho|ghs|github_pat|xox[a-z]|AKIA)[-_A-Za-z0-9]{16,}', '[REDACTED]')
    if ($t.Length -gt $max) { $t = $t.Substring(0, $max) }
    return $t
}
$script:stMode = 'read-only'
$script:stAhead = $null
$script:stBehind = $null
$script:stAction = 'none'
$script:stStray = 0
$script:stDone = $false
# SYNC2: <git-common-dir>/sync-status.json, once per run, atomic (temp file in the same directory, then replace/move), UTF-8 without BOM.
# Best effort by design: any failure here is swallowed and NEVER changes the exit code. Not written before the repo is known.
function Write-SyncStatus([string]$result, [string]$reason) {
    if ($script:stDone -or -not $script:commonDir) { return }
    $script:stDone = $true
    $tmp = ''
    try {
        $dest = Join-Path $script:commonDir 'sync-status.json'
        if (Test-Path -LiteralPath $dest) {
            if (([IO.File]::GetAttributes($dest) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return }   # never write through a link
        }
        $doc = [ordered]@{
            timestamp   = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
            mode        = $script:stMode
            ahead       = $script:stAhead
            behind      = $script:stBehind
            action      = $script:stAction
            result      = $result
            reason      = (Clean-Text $reason 300)
            stray_count = [int]$script:stStray
        }
        $json = ($doc | ConvertTo-Json -Compress)
        $tmp = Join-Path $script:commonDir ('sync-status.' + [Guid]::NewGuid().ToString('N') + '.tmp')
        [IO.File]::WriteAllText($tmp, $json + "`n", $utf8)
        if (Test-Path -LiteralPath $dest) { [IO.File]::Replace($tmp, $dest, $null) } else { [IO.File]::Move($tmp, $dest) }
        $tmp = ''
    }
    catch { }
    finally { if ($tmp) { try { [IO.File]::Delete($tmp) } catch { } } }
}
function Get-Sha256Hex([byte[]]$bytes) {
    $h = [Security.Cryptography.SHA256]::Create()
    try { return (($h.ComputeHash($bytes) | ForEach-Object { $_.ToString('x2') }) -join '') } finally { $h.Dispose() }
}
function Stop-Sync([int]$code, [string]$reason) {
    Write-Output "STOP $code $(Clean-Text $reason 220)"
    Write-SyncStatus 'error' $reason
    exit $code
}

function ConvertTo-ArgQuoted([string]$a) {
    if ($a.Length -gt 0 -and $a -notmatch '[\s"]') { return $a }
    $sb = New-Object Text.StringBuilder
    [void]$sb.Append('"')
    $bs = 0
    foreach ($c in $a.ToCharArray()) {
        if ($c -eq [char]92) { $bs++ }
        elseif ($c -eq [char]34) { [void]$sb.Append('\', $bs * 2 + 1); [void]$sb.Append('"'); $bs = 0 }
        else { if ($bs -gt 0) { [void]$sb.Append('\', $bs); $bs = 0 }; [void]$sb.Append($c) }
    }
    if ($bs -gt 0) { [void]$sb.Append('\', $bs * 2) }
    [void]$sb.Append('"')
    return $sb.ToString()
}

function Stop-ProcessTree([int]$procId) {
    try {
        $tk = Join-Path $env:SystemRoot 'System32\taskkill.exe'
        $psi = New-Object Diagnostics.ProcessStartInfo
        $psi.FileName = $tk
        $psi.Arguments = "/PID $procId /T /F"
        $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true
        $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
        $k = [Diagnostics.Process]::Start($psi)
        [void]$k.WaitForExit(10000)
    }
    catch { }
}

# One child process: argument array -> quoted command line, scrubbed environment, no stdin, hard timeout with tree kill.
# Returns Code (-1 on timeout/failure to start/stdout over the cap), Out (stdout lines, split on LF/CRLF only, never on a lone CR),
# Err (stderr lines), TimedOut, Truncated (SCAN2-fix: stdout was cut at the 8 MB cap or not fully read; a caller that must see ALL the
# output refuses on Truncated, a cut list is never "nothing found").
function Invoke-Proc([string]$exe, [string[]]$procArgs, [string]$cwd, [switch]$ScanRead, [int]$limitSec = 0) {
    $lim = if ($limitSec -gt 0) { $limitSec } else { $GitTimeoutSec }
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $exe
    $psi.Arguments = (@($procArgs | ForEach-Object { ConvertTo-ArgQuoted ([string]$_) }) -join ' ')
    $psi.WorkingDirectory = $cwd
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $utf8
    $psi.StandardErrorEncoding = $utf8
    $psi.EnvironmentVariables.Clear()
    foreach ($n in $envAllow) { $v = [Environment]::GetEnvironmentVariable($n); if ($v) { $psi.EnvironmentVariables[$n] = $v } }
    $psi.EnvironmentVariables['GIT_TERMINAL_PROMPT'] = '0'
    $p = $null
    try { $p = [Diagnostics.Process]::Start($psi) }
    catch { return [pscustomobject]@{ Code = -1; Truncated = $true; Out = @(); Err = @("cannot start: $($_.Exception.Message)"); TimedOut = $false } }
    try {
        $tOut = $p.StandardOutput.ReadToEndAsync()
        $tErr = $p.StandardError.ReadToEndAsync()
        try { $p.StandardInput.Close() } catch { }
        $timedOut = $false
        if (-not $p.WaitForExit($lim * 1000)) {
            $timedOut = $true
            Stop-ProcessTree $p.Id
            try { $p.Kill() } catch { }
            [void]$p.WaitForExit(5000)
        }
        # a detached grandchild can keep the pipes open after the child exited: never wait for EOF longer than the grace
        $grace = if ($timedOut) { 2000 } else { [Math]::Min($lim, 10) * 1000 }
        $o = ''; $e = ''
        $truncated = $true   # until the whole stdout was read
        try { if ($tOut.Wait($grace)) { $o = $tOut.Result; $truncated = $false } } catch { }
        try { if ($tErr.Wait(1000)) { $e = $tErr.Result } } catch { }
        # self-test seam (RYZHUK_SELFTEST=1 only, only for the scan-guard reads, can only lower the cap): RYZHUK_SCANGUARD_MAXOUT
        $cap = 8MB
        if ($ScanRead -and $env:RYZHUK_SELFTEST -ceq '1' -and $env:RYZHUK_SCANGUARD_MAXOUT -cmatch '\A[1-9][0-9]{0,15}\z') { $capN = [long]$env:RYZHUK_SCANGUARD_MAXOUT; if ($capN -lt $cap) { $cap = [int]$capN } }
        $overCap = ($o.Length -gt $cap)
        if ($overCap) { $o = $o.Substring(0, $cap); $truncated = $true }
        $code = -1
        if (-not $timedOut -and -not $overCap) { try { $code = $p.ExitCode } catch { $code = -1 } }
        return [pscustomobject]@{
            Code = $code
            Truncated = $truncated
            Out = @($o -split "`r?`n" | Where-Object { $_ -ne '' })
            Err = @($e -split "`r?`n" | Where-Object { $_ -ne '' })
            TimedOut = $timedOut
        }
    }
    finally { try { $p.Dispose() } catch { } }
}

function Git([string[]]$gitArgs) {
    $base = @('-C', $script:repoPath, '-c', 'core.quotepath=off', '-c', 'protocol.ext.allow=never', '-c', 'protocol.fd.allow=never')
    return (Invoke-Proc $script:gitExe ($base + $gitArgs) $script:repoPath)
}
function First-Line($r) { return ($r.Out | Select-Object -First 1) }

# ---------------------------------------------------------------- paths (reused from close-task.ps1: drive-letter only, no 8.3, no reparse)
function Test-PathUnder([string]$path, [string]$root) {
    $r = $root.TrimEnd('\', '/') + '\'
    $p = $path.TrimEnd('\', '/') + '\'
    return $p.StartsWith($r, [StringComparison]::OrdinalIgnoreCase)
}
function Test-HasReparseComponent([string]$full) {
    $cur = $full.Substring(0, 3)
    foreach ($seg in $full.Substring(3).Split([char[]]@('\', '/'), [StringSplitOptions]::RemoveEmptyEntries)) {
        $cur = Join-Path $cur $seg
        try { $attr = [IO.File]::GetAttributes($cur) } catch { return $false }
        if (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $true }
    }
    return $false
}
# A caller-supplied path: rooted drive-letter path only. UNC / \\?\ / \\.\ / relative / drive-relative, controls, a quote (PS 5.1
# trailing-backslash smuggling), wildcards, a second colon (NTFS stream), 8.3 segments, reserved device names and reparse points are refused.
function Resolve-SafePath([string]$name, [string]$value) {
    if ($value.Length -gt 240) { Stop-Sync 2 "usage: -$name is longer than 240 characters" }
    if ($value -cnotmatch '\A[A-Za-z]:[\\/][^\x00-\x1f"*?<>|:]*\z') {
        Stop-Sync 2 "usage: -$name must be a rooted drive-letter path (X:\...) without quotes, wildcards, streams or control characters"
    }
    if ($value -match '~\d') { Stop-Sync 2 "usage: -$name must not contain an 8.3 short-name segment (~<digit>)" }
    foreach ($seg in $value.Substring(3).Split([char[]]@('\', '/'), [StringSplitOptions]::RemoveEmptyEntries)) {
        if ($seg -ceq '..' -or $seg -ceq '.') { Stop-Sync 2 "usage: -$name must not contain . or .. segments" }
    }
    try { $full = [IO.Path]::GetFullPath($value) } catch { Stop-Sync 2 "usage: -$name is not a valid path" }
    foreach ($seg in $full.Substring(3).Split([char[]]@('\', '/'), [StringSplitOptions]::RemoveEmptyEntries)) {
        if ($seg -match '(?i)\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\..*)?\z') { Stop-Sync 2 "usage: -$name contains a reserved device name" }
    }
    if ($name -like 'BundleDir*') {
        foreach ($seg in $full.Split([char[]]@('\', '/'), [StringSplitOptions]::RemoveEmptyEntries)) { if ($seg -ieq 'audits') { Stop-Sync 2 "usage: -$name must not be under an audits directory" } }
    }
    if (Test-HasReparseComponent $full) { Stop-Sync 2 "usage: -$name must not pass through a junction, symlink or other reparse point" }
    if ($full.Length -gt 3) { $full = $full.TrimEnd('\', '/') }
    return $full
}

# ---------------------------------------------------------------- 1. arguments
if ($Rest.Count -gt 0) { Stop-Sync 2 "usage: unknown or extra argument: $(Clean-Text ($Rest -join ' ') 60)" }
if ($GitTimeoutSec -lt 1 -or $GitTimeoutSec -gt 3600) { Stop-Sync 2 'usage: -GitTimeoutSec must be 1..3600' }
# SYNC2 pinned copy: verify it before anything else (including the repo) is touched or any helper is loaded
$script:pinnedGuardText = $null
$script:pinnedPublishHash = ''
if ($Pinned) {
    if (-not $Repo) { Stop-Sync 2 'usage: -Pinned needs -Repo' }
    $pinOk = $false
    try {
        $self = $PSCommandPath
        $dirLeaf = Split-Path $PSScriptRoot -Leaf
        $mBytes = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot 'pinned-manifest.json'))
        if ($mBytes.Length -gt 0 -and $mBytes.Length -le 65536 -and [IO.Path]::GetFileName($self) -ceq 'sync-git.ps1') {
            $man = $utf8Strict.GetString($mBytes).TrimStart([char]0xFEFF) | ConvertFrom-Json
            $listed = @($man.files.PSObject.Properties | ForEach-Object { $_.Name })
            $texts = @{}
            $good = ($listed.Count -eq 3 -and $listed -ccontains 'sync-git.ps1' -and $listed -ccontains 'scan-range-guard.ps1' -and $listed -ccontains 'publish-main-pr.ps1')
            if ($good) {
                foreach ($n in @('sync-git.ps1', 'scan-range-guard.ps1', 'publish-main-pr.ps1')) {
                    $fb = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot $n))
                    $hx = Get-Sha256Hex $fb
                    if ($hx -cne ([string]$man.files.$n).ToLowerInvariant()) { $good = $false; break }
                    if ($n -ceq 'sync-git.ps1' -and $dirLeaf -cne $hx.Substring(0, 12)) { $good = $false; break }
                    $texts[$n] = $utf8Strict.GetString($fb).TrimStart([char]0xFEFF)
                    if ($n -ceq 'publish-main-pr.ps1') { $script:pinnedPublishHash = $hx }
                }
            }
            if ($good) { $script:pinnedGuardText = [string]$texts['scan-range-guard.ps1']; $pinOk = $true }
        }
    }
    catch { $pinOk = $false }
    if (-not $pinOk) { Stop-Sync 2 'pinned copy modified' }
}
if ($Auto -and ($Pull -or $Push -or $Apply)) { Stop-Sync 2 'usage: -Auto is exclusive: do not combine it with -Pull, -Push or -Apply' }
if ($Pull -and $Push) { Stop-Sync 2 'usage: -Pull and -Push are exclusive (the state decides which one can apply)' }
$modeParts = @()
if ($Auto) { $modeParts += 'auto' }
if ($Pull) { $modeParts += 'pull' }
if ($Push) { $modeParts += 'push' }
if ($Apply) { $modeParts += 'apply' }
if ($modeParts.Count -gt 0) { $script:stMode = ($modeParts -join '+') }
$gitCmd = Get-Command git -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $gitCmd) { Stop-Sync 2 'usage: git not found' }
$script:gitExe = $gitCmd.Source
if (-not $Repo) { $Repo = Split-Path $PSScriptRoot -Parent }
$repoFull = Resolve-SafePath 'Repo' $Repo
if (-not (Test-Path -LiteralPath $repoFull -PathType Container)) { Stop-Sync 2 "usage: -Repo not found: $(Clean-Text $repoFull 100)" }
$script:repoPath = $repoFull

$tl = Invoke-Proc $script:gitExe @('-C', $repoFull, 'rev-parse', '--path-format=absolute', '--show-toplevel', '--git-dir', '--git-common-dir') $repoFull
if ($tl.Code -ne 0 -or $tl.Out.Count -ne 3) { Stop-Sync 2 "usage: -Repo is not a git working tree: $(Clean-Text $repoFull 100)" }
try { $top = [IO.Path]::GetFullPath($tl.Out[0]).TrimEnd('\', '/'); $gitDir = [IO.Path]::GetFullPath($tl.Out[1]).TrimEnd('\', '/'); $common = [IO.Path]::GetFullPath($tl.Out[2]).TrimEnd('\', '/') }
catch { Stop-Sync 2 'usage: git returned an unusable path' }
if ($top -ine $repoFull.TrimEnd('\', '/')) { Stop-Sync 2 '-Repo is a subdirectory or an alias of the checkout; give the main checkout root' }
if ($gitDir -ine $common) { Stop-Sync 2 'usage: -Repo is a linked worktree, it must be the main checkout' }
$script:commonDir = $common

function Resolve-OutsideRepo([string]$name, [string]$value) {
    $full = Resolve-SafePath $name $value
    foreach ($root in @($script:repoPath, $script:commonDir)) {
        if (Test-PathUnder $full $root) { Stop-Sync 2 "usage: -$name must be outside the repository and the git directory" }
    }
    return $full
}

# ---------------------------------------------------------------- 2. STATO.json (read-only): active task ids
$statoGiven = [bool]$StatoDir
if ($statoGiven) { $StatoDir = Resolve-OutsideRepo 'StatoDir' $StatoDir }
elseif ($sessionsDefault) { $StatoDir = Resolve-OutsideRepo 'StatoDir (default)' $sessionsDefault }
$activeIds = @()
$activeBranches = @()
$statoNote = ''
$autoNoStray = $false
$statoFile = if ($StatoDir) { Join-Path $StatoDir 'STATO.json' } else { '' }
if (-not $statoFile -or -not (Test-Path -LiteralPath $statoFile -PathType Leaf)) {
    if ($statoGiven) { Stop-Sync 2 "usage: STATO.json not found in -StatoDir" }
    if ($Apply) { Stop-Sync 2 'usage: STATO.json not found in the default directory: -Apply fails closed (give -StatoDir)' }
    if ($Auto) { $autoNoStray = $true; $statoNote = 'NOTE auto: STATO.json not found in the default directory: stray cleanup skipped (sync still runs)' }
    else { $statoNote = 'NOTE STATO.json not found in the default directory: no active ids (read-only run)' }
}
else {
    if (Test-HasReparseComponent ([IO.Path]::GetFullPath($statoFile))) { Stop-Sync 2 'usage: STATO.json passes through a reparse point' }
    try {
        $len = (New-Object IO.FileInfo $statoFile).Length
        if ($len -gt $maxStatoBytes) { Stop-Sync 2 "usage: STATO.json is larger than $($maxStatoBytes / 1MB) MB" }
        $bytes = [IO.File]::ReadAllBytes($statoFile)
    }
    catch { Stop-Sync 2 "usage: STATO.json is unreadable: $(Clean-Text $_.Exception.Message 80)" }
    if ($bytes.Length -gt $maxStatoBytes) { Stop-Sync 2 'usage: STATO.json is too large' }
    if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { Stop-Sync 2 'usage: STATO.json contains a NUL byte' }
    try { $json = $utf8Strict.GetString($bytes) } catch { Stop-Sync 2 'usage: STATO.json is not valid UTF-8' }
    $json = $json.TrimStart([char]0xFEFF)
    try { $doc = $json | ConvertFrom-Json } catch { Stop-Sync 2 'usage: STATO.json is not valid JSON' }
    if ($null -eq $doc -or $null -eq $doc.PSObject.Properties['task'] -or $null -eq $doc.task -or $doc.task -isnot [pscustomobject]) {
        Stop-Sync 2 'usage: STATO.json has no "task" object'
    }
    $activeStates = @('lanciata', 'implementata', 'in_review', 'gate')
    $knownInactive = @('in_coda', 'unita', 'chiusa', 'annullata')
    foreach ($prop in $doc.task.PSObject.Properties) {
        if ($prop.Name -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9._-]{0,39}\z' -or $prop.Name.Contains('..')) { Stop-Sync 2 'usage: STATO.json has an invalid task id' }
        $t = $prop.Value
        if ($t -isnot [pscustomobject] -or $null -eq $t.PSObject.Properties['stato'] -or $t.stato -isnot [string]) { Stop-Sync 2 'usage: STATO.json has a task without a string "stato"' }
        $state = [string]$t.stato
        $isActive = $false
        if ($activeStates -ccontains $state) { $isActive = $true }
        elseif ($state -ceq 'fallita') {
            $tries = 0
            try { $tries = [int]$t.tentativi } catch { $tries = 0 }
            if ($tries -lt 2) { $isActive = $true }
        }
        elseif ($knownInactive -cnotcontains $state) { $isActive = $true }   # unknown state: protect the branch
        if ($isActive) {
            $activeIds += $prop.Name
            if ($null -ne $t.PSObject.Properties['branch'] -and $t.branch -is [string] -and $t.branch) { $activeBranches += [string]$t.branch }
        }
    }
}
function Test-ActiveBranch([string]$name) {
    foreach ($ab in $activeBranches) { if ($ab -ieq $name) { return $true } }
    $m = [regex]::Match($name, '\A(?:task|claude)/(.+)\z')
    if (-not $m.Success) { return $false }
    $rest = $m.Groups[1].Value
    foreach ($id in $activeIds) {
        if ($rest -ieq $id) { return $true }
        if ($rest.StartsWith($id + '-', [StringComparison]::OrdinalIgnoreCase) -or $rest.StartsWith($id + '/', [StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    return $false
}

# ---------------------------------------------------------------- 3. git state
function Test-BranchName([string]$n) {
    if ($n -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9._/-]{0,99}\z') { return $false }
    if ($n.Contains('..') -or $n.Contains('//') -or $n.Contains('/.') -or $n.EndsWith('/') -or $n.EndsWith('.') -or $n.EndsWith('.lock') -or $n.Contains('.lock/') -or $n.Contains('@{')) { return $false }
    return $true
}
function Test-Ancestor([string]$a, [string]$b) {
    if ($a -cnotmatch '\A[0-9a-f]{40,64}\z' -or $b -cnotmatch '\A[0-9a-f]{40,64}\z') { return $false }
    return ((Git @('merge-base', '--is-ancestor', $a, $b)).Code -eq 0)
}

function Invoke-Fetch {
    $fe = Git @('fetch', '--quiet', '--prune', '--no-tags', '--no-write-fetch-head', '--', $remote, "+refs/heads/*:refs/remotes/$remote/*")
    if ($fe.Code -ne 0) {
        $why = if ($fe.TimedOut) { 'timed out' } else { Clean-Text ($fe.Err | Select-Object -Last 1) 100 }
        Stop-Sync 2 "usage: cannot fetch ${remote}: $why"
    }
}

function Get-State {
    $st = @{}
    $m = Git @('rev-parse', '--verify', '--quiet', "refs/heads/$mainName^{commit}")
    $o = Git @('rev-parse', '--verify', '--quiet', "refs/remotes/$remote/$mainName^{commit}")
    $mainSha = First-Line $m; $originSha = First-Line $o
    if ($m.Code -ne 0 -or $mainSha -cnotmatch '\A[0-9a-f]{40,64}\z') { Stop-Sync 2 "usage: no local branch $mainName" }
    if ($o.Code -ne 0 -or $originSha -cnotmatch '\A[0-9a-f]{40,64}\z') { Stop-Sync 2 "usage: no $remote/$mainName after the fetch" }
    $st.MainSha = $mainSha; $st.OriginSha = $originSha
    $rl = Git @('rev-list', '--left-right', '--count', "refs/heads/$mainName...refs/remotes/$remote/$mainName")
    $cnt = (First-Line $rl) -split '\s+'
    if ($rl.Code -ne 0 -or $cnt.Count -ne 2) { Stop-Sync 2 'usage: cannot compare main with origin/main' }
    $st.Ahead = [int]$cnt[0]; $st.Behind = [int]$cnt[1]
    $hd = Git @('symbolic-ref', '--short', '-q', 'HEAD')
    $st.Current = if ($hd.Code -eq 0) { First-Line $hd } else { '' }
    # worktrees: porcelain blocks; the first is the main checkout
    $wl = Git @('worktree', 'list', '--porcelain')
    if ($wl.Code -ne 0) { Stop-Sync 2 'usage: cannot list worktrees' }
    $held = @{}; $nwt = 0
    foreach ($l in $wl.Out) {
        if ($l.StartsWith('worktree ')) { $nwt++ }
        elseif ($l.StartsWith('branch refs/heads/')) { $held[$l.Substring('branch refs/heads/'.Length)] = $true }
    }
    $st.Worktrees = [Math]::Max(0, $nwt - 1)
    $fr = Git @('for-each-ref', '--format=%(objectname)%09%(symref)%09%(refname)', 'refs/heads', "refs/remotes/$remote")
    if ($fr.Code -ne 0) { Stop-Sync 2 'usage: cannot list refs' }
    if ($fr.Out.Count -gt $maxRefs) { Stop-Sync 2 "usage: more than $maxRefs branch refs, refusing to guess" }
    $branches = @()
    foreach ($line in $fr.Out) {
        $f = $line.Split("`t")
        if ($f.Count -ne 3) { Stop-Sync 2 'usage: unexpected for-each-ref output' }
        $sha = $f[0]; $sym = $f[1]; $ref = $f[2]
        if ($sha -cnotmatch '\A[0-9a-f]{40,64}\z') { Stop-Sync 2 'usage: unexpected object id in for-each-ref output' }
        if ($sym) { continue }                                   # origin/HEAD
        $isRemote = $ref.StartsWith("refs/remotes/$remote/", [StringComparison]::Ordinal)
        $name = if ($isRemote) { $ref.Substring("refs/remotes/$remote/".Length) } else { $ref.Substring('refs/heads/'.Length) }
        if ($name -ceq $mainName) { continue }
        $b = @{ Remote = $isRemote; Name = $name; Sha = $sha; Valid = (Test-BranchName $name) }
        $b.Active = $b.Valid -and (Test-ActiveBranch $name)
        $b.Held = (-not $isRemote) -and ($held.ContainsKey($name) -or $name -ceq $st.Current)
        $b.Merged = $false
        if ($b.Valid) { $b.Merged = Test-Ancestor $sha $(if ($isRemote) { $originSha } else { $mainSha }) }
        # SYNC3: an unmerged origin publish/main-<12 hex> branch is a pending PR (publish-main-pr.ps1), not a stray, ONLY when its tip is also
        # an ancestor of local main (the helper pushes an already-scanned main tip); any other unmerged work under that name stays a stray; merged ones are cleaned up
        $b.Pending = $isRemote -and $b.Valid -and (-not $b.Merged) -and ($name -cmatch '\Apublish/main-[0-9a-f]{12}\z') -and (Test-Ancestor $sha $mainSha)
        $b.Stray = (-not $b.Active) -and (-not $b.Held) -and (-not $b.Pending)
        $branches += , $b
    }
    $st.Branches = $branches
    return $st
}

Invoke-Fetch
$state = Get-State
$script:stAhead = $state.Ahead; $script:stBehind = $state.Behind

# SYNC2: which action runs. -Auto picks the single safe one from the state; explicit switches keep their meaning.
$doPull = [bool]$Pull
$doPush = [bool]$Push
$doApply = [bool]$Apply
$divergedStop = $false
if ($Auto) {
    $doApply = (-not $autoNoStray)
    if ($state.Ahead -gt 0 -and $state.Behind -gt 0) { $divergedStop = $true }
    elseif ($state.Behind -gt 0) { $doPull = $true }
    elseif ($state.Ahead -gt 0) { $doPush = $true }
}
elseif ($Pull -and $state.Ahead -gt 0 -and $state.Behind -gt 0) { $divergedStop = $true }
if ($divergedStop) {
    $doPull = $false; $doPush = $false; $doApply = $false
    Write-Output "STOP diverged ahead $($state.Ahead) behind $($state.Behind)"
}

function Test-CloseLockLive {
    $lock = Join-Path $script:commonDir 'ryzhuk-close-task.lock'
    if (-not (Test-Path -LiteralPath $lock -PathType Leaf)) { return $false }
    $holder = 0
    try { $holder = [int]([IO.File]::ReadAllText($lock).Trim()) } catch { $holder = 0 }
    if ($holder -gt 0) { try { $null = Get-Process -Id $holder -ErrorAction Stop; return $true } catch { } }
    try { if (((Get-Date) - (Get-Item -LiteralPath $lock).LastWriteTime).TotalSeconds -lt 30) { return $true } } catch { return $true }
    return $false
}
# ---------------------------------------------------------------- 4. -Push preflight (fail closed, before ANY change)
$pushPlan = $false
$refuse = @()
$leakDir = ''
$gitleaks = $null
if ($doPush) {
    $gitleaks = Get-Command gitleaks -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $gitleaks) { Stop-Sync 11 'gitleaks is not on PATH (fail closed, nothing changed)' }
    # SCAN2: the scanned commits must not be able to suppress the scan (inline allow marker, .gitleaks* files); no override flag exists
    $scanGuard = Join-Path $PSScriptRoot 'scan-range-guard.ps1'
    $publishHelper = Join-Path $PSScriptRoot 'publish-main-pr.ps1'
    if (-not $Pinned -and -not (Test-Path -LiteralPath $scanGuard -PathType Leaf)) { Stop-Sync 11 'scripts/scan-range-guard.ps1 is missing (fail closed, nothing changed)' }
    if ($Pinned) { . ([ScriptBlock]::Create($script:pinnedGuardText)) } else { . $scanGuard }
    $scanRunner = { param([string]$dir, [string[]]$a) Invoke-Proc $script:gitExe (@('-C', $dir, '-c', 'protocol.ext.allow=never', '-c', 'protocol.fd.allow=never') + $a) $dir -ScanRead }
    if ($state.Ahead -eq 0 -and $state.Behind -eq 0) { Write-Output 'NOTE push: main already equals origin/main' }
    elseif ($state.Behind -gt 0) { $refuse += "REFUSE push: origin/main is not an ancestor of main (ahead $($state.Ahead) behind $($state.Behind)); nothing pushed" }
    elseif (-not $Pinned -and -not (Test-Path -LiteralPath $publishHelper -PathType Leaf)) { Stop-Sync 11 'scripts/publish-main-pr.ps1 is missing (fail closed, nothing changed)' }
    elseif ($state.Current -cne $mainName) { $refuse += "REFUSE push: the checkout is on '$(Clean-Text $state.Current 60)', not main" }
    else {
        $dirty = Git @('status', '--porcelain', '--untracked-files=all')
        if ($dirty.Code -ne 0) { Stop-Sync 2 'usage: cannot read the working tree status' }
        if ($dirty.Out.Count -gt 0) { $refuse += 'REFUSE push: the checkout has changes or untracked files' }
        elseif (-not (Test-Ancestor $state.OriginSha $state.MainSha)) { $refuse += 'REFUSE push: origin/main is not an ancestor of main' }
        elseif (Test-CloseLockLive) { $refuse += 'REFUSE push: a close-task run holds its lock; nothing pushed' }
        else { $pushPlan = $true }
    }
    if ($pushPlan) {
        # gitleaks on a throwaway --no-checkout clone; config from ORIGIN's tree (the already-published base): the unpushed commits under
        # scan can neither supply a config/allowlist nor a .gitleaksignore; no config on origin = built-in defaults
        $dir = Join-Path ([IO.Path]::GetTempPath()) ('ryzhuk-sync-gl-' + [Guid]::NewGuid().ToString('N'))
        $leakMsg = ''
        try {
            New-Item -ItemType Directory -Path $dir -Force | Out-Null
            $clone = Join-Path $dir 'scan'; $cfg = Join-Path $dir 'gitleaks.toml'
            $text = "[extend]`nuseDefault = true`n"
            if ((Git @('cat-file', '-e', "$($state.OriginSha):.gitleaks.toml")).Code -eq 0) {
                $show = Git @('show', "$($state.OriginSha):.gitleaks.toml")
                if ($show.Code -ne 0) { $leakMsg = 'cannot read .gitleaks.toml from origin/main' }
                else { $text = ($show.Out -join "`n") + "`n" }
            }
            if (-not $leakMsg) {
                [IO.File]::WriteAllText($cfg, $text, $utf8)
                $cl = Git @('clone', '--quiet', '--no-checkout', '--', $script:repoPath, $clone)
                if ($cl.Code -ne 0) { $leakMsg = 'cannot create the scan clone' }
            }
            # SCAN2: refuse an allow marker / scanner config change inside the range, on the very clone gitleaks reads (exit 11 before the push)
            if (-not $leakMsg) { $leakMsg = [string](Test-ScanRange -GitRunner $scanRunner -Dir $clone -Base $state.OriginSha -Tip $state.MainSha) }
            if (-not $leakMsg) {
                $g = Invoke-Proc $gitleaks.Source @('detect', '--source', $clone, "--log-opts=$($state.OriginSha)..$($state.MainSha)", '--config', $cfg, '--no-banner', '--redact', '--ignore-gitleaks-allow') $dir
                if ($g.Code -ne 0) {
                    $hint = @($g.Out | Where-Object { $_ -match '^(RuleID|File|Line|Commit):' } | Select-Object -First 3) -join '; '
                    $leakMsg = "gitleaks exit $($g.Code)$(if ($g.TimedOut) { ' (timed out)' }) $hint"
                }
            }
        }
        catch { $leakMsg = "gitleaks scan failed: $(Clean-Text $_.Exception.Message 80)" }
        finally { if (Test-Path -LiteralPath $dir) { try { Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue } catch { } } }
        if ($leakMsg) { Stop-Sync 11 $leakMsg }
    }
}

# ---------------------------------------------------------------- 5. -Apply
function Get-BundleDir {
    if ($BundleDir) { return (Resolve-OutsideRepo 'BundleDir' $BundleDir) }
    if (-not $home1) { Stop-Sync 2 'usage: no USERPROFILE and no -BundleDir' }
    return (Resolve-OutsideRepo 'BundleDir (default)' (Join-Path $home1 '.claude\tools\sessions\bundles'))
}
$changed = $false
$actionLines = @()
$pulled = $false
$pushed = $false
$pushFailed = $false

# ---------------------------------------------------------------- 4b. -Pull (SYNC2): fast-forward local main from origin/main, nothing else
if ($doPull) {
    if ($state.Behind -eq 0) { Write-Output 'NOTE pull: nothing to pull (origin/main is not ahead of main)' }
    elseif ($state.Ahead -gt 0) { $refuse += "REFUSE pull: main has local commits (ahead $($state.Ahead) behind $($state.Behind)); nothing changed" }
    elseif (-not (Test-Ancestor $state.MainSha $state.OriginSha)) { $refuse += 'REFUSE pull: main is not an ancestor of origin/main; nothing changed' }
    elseif ($state.Current -cne $mainName) { $refuse += "REFUSE pull: the checkout is on '$(Clean-Text $state.Current 60)', not $mainName; nothing changed" }
    else {
        $dirty = Git @('status', '--porcelain', '--untracked-files=all')
        if ($dirty.Code -ne 0) { Stop-Sync 2 'usage: cannot read the working tree status' }
        if ($dirty.Out.Count -gt 0) { $refuse += 'REFUSE pull: the checkout has changes or untracked files; nothing changed' }
        elseif (Test-CloseLockLive) { $refuse += 'REFUSE pull: a close-task run holds its lock; nothing changed' }
        else {
            # right before the merge: both tips must still be the ones inspected (a concurrent commit or fetch must not slip in)
            $nowMain = First-Line (Git @('rev-parse', '--verify', '--quiet', "refs/heads/$mainName^{commit}"))
            $nowOrigin = First-Line (Git @('rev-parse', '--verify', '--quiet', "refs/remotes/$remote/$mainName^{commit}"))
            $nowHead = First-Line (Git @('symbolic-ref', '-q', 'HEAD'))
            if ($nowHead -cne "refs/heads/$mainName") { $refuse += 'REFUSE pull: HEAD is no longer on main since the check; nothing changed' }
            elseif ($nowMain -cne $state.MainSha -or $nowOrigin -cne $state.OriginSha) { $refuse += 'REFUSE pull: main or origin/main moved since the check; nothing changed' }
            else {
                # the exact sha (validated 40-64 hex by Get-State), --ff-only: never a merge commit, never a reset or rebase
                $mg = Git @('merge', '--ff-only', '--quiet', $state.OriginSha)
                $newMain = First-Line (Git @('rev-parse', '--verify', '--quiet', "refs/heads/$mainName^{commit}"))
                if ($mg.Code -ne 0) { $refuse += "REFUSE pull: git merge --ff-only failed: $(if ($mg.TimedOut) { 'timed out' } else { Clean-Text ($mg.Err | Select-Object -Last 1) 100 })" }
                elseif ($newMain -cne $state.OriginSha) { $refuse += 'REFUSE pull: main does not equal origin/main after the merge' }
                else {
                    $pulled = $true
                    $script:stAction = 'pull'
                    $actionLines += "PULLED $($state.MainSha.Substring(0, 7))..$($state.OriginSha.Substring(0, 7))"
                    $state = Get-State
                }
            }
        }
    }
}

if ($doApply -and -not ($Auto -and $refuse.Count -gt 0)) {
    $strays = @($state.Branches | Where-Object { $_.Stray })
    if ($strays.Count -gt 0) {
        if ($state.Current -cne $mainName) { $refuse += "REFUSE apply: the checkout is on '$(Clean-Text $state.Current 60)', not $mainName; nothing deleted" }
        elseif (Test-CloseLockLive) { $refuse += 'REFUSE apply: a close-task run holds its lock; nothing deleted' }
        else {
            $bundleRoot = ''
            $stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMddTHHmmss')
            foreach ($b in $strays) {
                if (-not $b.Valid) { continue }
                $full = if ($b.Remote) { "refs/remotes/$remote/$($b.Name)" } else { "refs/heads/$($b.Name)" }
                $label = if ($b.Remote) { "$remote/$($b.Name)" } else { $b.Name }
                if ($b.Merged) {
                    # re-verify the tip right before the delete (it may have moved since the listing)
                    $cur = First-Line (Git @('rev-parse', '--verify', '--quiet', $full))
                    if ($cur -cne $b.Sha) { $actionLines += "KEEP $label tip moved since the listing"; continue }
                    if ($b.Remote) {
                        $d = Git @('push', '--delete', "--force-with-lease=refs/heads/$($b.Name):$($b.Sha)", $remote, "refs/heads/$($b.Name)")
                        if ($d.Code -eq 0) { $actionLines += "DELETED remote $($b.Name)"; $changed = $true }
                        else { $actionLines += "KEEP $label remote delete failed: $(if ($d.TimedOut) { 'timed out' } else { Clean-Text ($d.Err | Select-Object -Last 1) 80 })" }
                    }
                    else {
                        $d = Git @('branch', '-d', '--', $b.Name)
                        if ($d.Code -eq 0) { $actionLines += "DELETED local $($b.Name)"; $changed = $true }
                        else { $actionLines += "KEEP $label git branch -d refused: $(Clean-Text ($d.Err | Select-Object -Last 1) 80)" }
                    }
                }
                elseif ($Auto) { continue }   # -Auto never bundles or deletes unmerged work: it stays reported as STRAY
                else {
                    if (-not $bundleRoot) {
                        $bundleRoot = Get-BundleDir
                        try { New-Item -ItemType Directory -Path $bundleRoot -Force | Out-Null } catch { Stop-Sync 2 "usage: cannot create the bundle directory: $(Clean-Text $_.Exception.Message 80)" }
                    }
                    $kind = if ($b.Remote) { 'remote' } else { 'local' }
                    $file = Join-Path $bundleRoot ("{0}-{1}-{2}-{3}.bundle" -f $stamp, $kind, ($b.Name -replace '/', '_'), $b.Sha.Substring(0, 12))
                    $existing = @(Get-ChildItem -LiteralPath $bundleRoot -File -Filter ("*-{0}-{1}-{2}.bundle" -f $kind, ($b.Name -replace '/', '_'), $b.Sha.Substring(0, 12)) -ErrorAction SilentlyContinue)
                    if ($existing.Count -gt 0) { $file = $existing[0].FullName }
                    else {
                        $bu = Git @('bundle', 'create', $file, $full)
                        if ($bu.Code -ne 0) { $actionLines += "KEEP $label bundle failed: $(Clean-Text ($bu.Err | Select-Object -Last 1) 80)"; continue }
                    }
                    $vf = Git @('bundle', 'verify', $file)
                    if ($vf.Code -ne 0) { $actionLines += "KEEP $label bundle does not verify"; continue }
                    $actionLines += "BUNDLED $label $file"
                }
            }
        }
    }
}

# ---------------------------------------------------------------- 6. -Push
if ($doPush -and $pushPlan -and $refuse.Count -eq 0) {
    # right before the push: the scanned SHA must still be main's tip and no close-task may have started since the preflight
    $nowMain = First-Line (Git @('rev-parse', '--verify', '--quiet', "refs/heads/$mainName^{commit}"))
    $pu = $null
    $pinHelperOk = $true
    if ($Pinned) { try { $pinHelperOk = ((Get-Sha256Hex ([IO.File]::ReadAllBytes($publishHelper))) -ceq $script:pinnedPublishHash) } catch { $pinHelperOk = $false } }
    if (-not $pinHelperOk) { $refuse += 'REFUSE push: pinned publish helper modified since the start; nothing pushed' }
    elseif ($nowMain -cne $state.MainSha) { $refuse += "REFUSE push: main moved since the scan ($($state.MainSha.Substring(0, 7)) -> $(if ($nowMain.Length -ge 7) { $nowMain.Substring(0, 7) } else { 'unknown' })); nothing pushed" }
    elseif (Test-CloseLockLive) { $refuse += 'REFUSE push: a close-task run holds its lock; nothing pushed' }
    else {
        # SYNC3: the scanned SHA goes out as a PR branch + PR (never `git push origin main`: protected); the helper re-checks main == SHA and the ancestry
        $psExe = Join-Path $PSHOME 'powershell.exe'
        $pu = Invoke-Proc $psExe @('-NoProfile', '-File', $publishHelper, '-Repo', $script:repoPath, '-Sha', $state.MainSha, '-TimeoutSec', [string]$GitTimeoutSec) $script:repoPath -limitSec ([Math]::Min(3600, $GitTimeoutSec * 10))
    }
    if ($null -eq $pu) { }
    elseif ($pu.Code -eq 0) {
        $prLine = Clean-Text ($pu.Out | Where-Object { $_ -match '^(PR|NOTE) ' } | Select-Object -Last 1) 200
        $actionLines += "PUBLISHED pr main $($state.OriginSha.Substring(0, 7))..$($state.MainSha.Substring(0, 7)) $prLine"; $changed = $true; $pushed = $true; $script:stAction = 'push'
    }
    else { $pushFailed = $true; $actionLines += "REFUSE push: publish failed: $(if ($pu.TimedOut) { 'timed out' } else { Clean-Text ($pu.Out | Select-Object -Last 1) 160 })"; $changed = $true }
}

# ---------------------------------------------------------------- 7. report
if ($changed) { Invoke-Fetch; $state = Get-State }
foreach ($l in $actionLines) { Write-Output (Clean-Text $l 400) }
foreach ($r in $refuse) { Write-Output $r }
if ($statoNote) { Write-Output $statoNote }
$locals = @($state.Branches | Where-Object { -not $_.Remote }).Count
$remotes = @($state.Branches | Where-Object { $_.Remote }).Count
Write-Output ("SYNC main ahead {0} behind {1} branches-local {2} branches-remote {3} worktrees {4} active {5}" -f $state.Ahead, $state.Behind, $locals, $remotes, $state.Worktrees, @($activeIds).Count)
$strayCount = 0
foreach ($b in $state.Branches) {
    if (-not $b.Stray) { continue }
    $strayCount++
    $label = if ($b.Remote) { "$remote/$($b.Name)" } else { $b.Name }
    $reason = if (-not $b.Valid) { 'invalid-name' } elseif ($b.Merged) { 'merged' } else { 'unmerged' }
    Write-Output ("STRAY {0} {1}" -f (Clean-Text $label 120), $reason)
}

# ---------------------------------------------------------------- 8. exit code + status file (SYNC2)
$exitCode = 1
if (($state.Ahead -eq 0 -or $pushed) -and $state.Behind -eq 0 -and $strayCount -eq 0 -and $refuse.Count -eq 0) { $exitCode = 0 }
$script:stAhead = $state.Ahead; $script:stBehind = $state.Behind; $script:stStray = $strayCount
if ($script:stAction -ceq 'none' -and @($actionLines | Where-Object { $_.StartsWith('DELETED ', [StringComparison]::Ordinal) }).Count -gt 0) { $script:stAction = 'apply' }
$statusResult = 'aligned'; $statusReason = 'main equals origin/main'
if ($state.Ahead -gt 0 -and $state.Behind -gt 0) { $statusResult = 'diverged'; $statusReason = "diverged ahead $($state.Ahead) behind $($state.Behind)" }
elseif ($pulled) { $statusResult = 'pulled'; $statusReason = "fast-forwarded main to $($state.OriginSha.Substring(0, 7))" }
elseif ($pushed -and $state.Ahead -gt 0) { $statusResult = 'pending-pr'; $statusReason = "published main $($state.MainSha.Substring(0, 7)) through a PR; origin/main not updated yet (checks or merge pending)" }
elseif ($pushed) { $statusResult = 'pushed'; $statusReason = "published main $($state.MainSha.Substring(0, 7)) through a PR" }
elseif ($refuse.Count -gt 0) { $statusResult = 'refused'; $statusReason = [string]($refuse | Select-Object -First 1) }
elseif ($pushFailed) { $statusResult = 'refused'; $statusReason = 'git push failed' }
elseif ($state.Ahead -gt 0 -or $state.Behind -gt 0) { $statusResult = 'refused'; $statusReason = "no action taken: ahead $($state.Ahead) behind $($state.Behind)" }
Write-SyncStatus $statusResult $statusReason
exit $exitCode
