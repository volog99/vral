<#
.SYNOPSIS
  Integrates a finished task worktree into a branch at zero AI tokens (TOOLS1, DEC-032): squash to one commit, rebase,
  fast-forward, optional plain push, then remove the worktree and the task branch.

.DESCRIPTION
  Refuses (exit 2, nothing changed) unless: -Worktree is the top of a linked worktree (not the main checkout) on a branch
  other than -Into, with no changes (untracked files included); the main checkout is on -Into with no tracked changes; the
  task branch has at least one commit beyond its merge-base with -Into. Untracked non-ignored files count as changes in
  both checkouts. -Into is mandatory and is never main (any case): main advances only through scripts/close-task.ps1
  and the publish PR (full gate, scan guard).
  Steps, one output line each:
    SQUASH   in the worktree: git reset --soft <merge-base>, then one commit. Message: -Message (an existing file, read as
             UTF-8, or the text itself; default the subject of the first task commit) plus a trailing block of the
             Co-Authored-By:/Claude-Session: trailers found in any task commit (deduplicated, never repeated).
    REBASE   git rebase <Into> in the worktree; on failure git rebase --abort, the branch is reset to its original tip, exit 1.
    MERGE    git merge --ff-only <rebased sha> in the main checkout.
    LEAKS    only with -Push, before the merge, the same protections as close-task (SCAN2): on a throwaway --no-checkout
             clone, first scripts/scan-range-guard.ps1 (this script's own directory) on <origin/Into tip>..<new tip>
             (refuses an added inline allow marker and any change to a .gitleaks* path), then gitleaks detect --no-banner
             --redact --ignore-gitleaks-allow "--log-opts=-m <origin tip>..<new tip>" (-m: gitleaks 8.30.1 appends log-opts to
             `git log -p -U0`, so the diff a merge commit adds by itself is scanned too), run with the temp dir as working
             directory. Trusted config: .gitleaks.toml and .gitleaksignore of origin/main (fetched; else built-in rules and
             no ignore list), never of the task, of <Into> or of the origin tip of <Into>.
             A refusal, finding or scan error: the task branch is reset to its original tip, nothing merged or pushed,
             exit 1. Refused up front (exit 2, nothing changed) unless -NoSecretScan: gitleaks not found, the guard missing
             or not loadable (it requires Windows PowerShell), origin has no <Into> or no main. -NoSecretScan prints
             `WARN: pushed without gitleaks (-NoSecretScan)`. -GitleaksCmd other than exactly `gitleaks` (resolved from PATH) is
             refused with exit 2 before any process runs, with or without -Push (PERMASK1FIX4: no prompt, so no program by name).
    PUSH     only with -Push: git push origin <sha>:refs/heads/<Into>, never forced (a rejected push exits 1, worktree kept).
    REMOVED  git worktree remove <path> (never --force).
    DELETED  git branch -D <task branch>, only while it still points at the integrated sha; skipped with -KeepBranch.
  Last line: INTEGRATED <sha12>. Exit codes: 0 ok, 1 a step failed, 2 usage/refused.

.EXAMPLE
  powershell -NoProfile -File scripts/integrate-task.ps1 -Worktree .claude/worktrees/t1 -Into claude/session-branch -Push
#>
param(
    [string]$Worktree = '',
    [string]$Into = '',
    [string]$Message = '',
    [switch]$Push,
    [switch]$NoSecretScan,
    [string]$GitleaksCmd = 'gitleaks',
    [switch]$KeepBranch
)

$ErrorActionPreference = 'Stop'
$env:GIT_TERMINAL_PROMPT = '0'
$MaxMessageChars = 8192
$MaxMessageFileBytes = 8192
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Stop-With([int]$code, [string]$line) {
    Write-Output $line
    exit $code
}
function Invoke-Git([string]$dir, [string[]]$gitArgs) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $o = @(& git -C $dir @gitArgs 2>&1 | ForEach-Object { "$_" }) }
    finally { $ErrorActionPreference = $prev }
    return [pscustomobject]@{ Code = $LASTEXITCODE; Out = $o; Text = (($o -join "`n").Trim()) }
}
function Get-Value([string]$dir, [string[]]$gitArgs, [string]$what) {
    $r = Invoke-Git $dir $gitArgs
    if ($r.Code -ne 0) { Stop-With 2 "REFUSED: $what ($($r.Text))" }
    return $r.Text
}
function Get-NormPath([string]$p) { return [IO.Path]::GetFullPath($p).TrimEnd('\', '/') }
function Short([string]$sha) { return $sha.Substring(0, [Math]::Min(12, $sha.Length)) }

# ---- arguments ----
if (-not $Worktree -or -not $Into) { Stop-With 2 'usage: integrate-task.ps1 -Worktree <path> -Into <branch> [-Message <file|text>] [-Push [-NoSecretScan]] [-KeepBranch]' }
# PERMASK1FIX4: the script runs without a permission prompt (DEC-038), so -GitleaksCmd cannot name a program: only `gitleaks`, resolved
# from PATH. Checked first, before any process starts; no override.
if ($GitleaksCmd -cne 'gitleaks') { Stop-With 2 "REFUSED: -GitleaksCmd must be exactly 'gitleaks' (resolved from PATH); nothing ran" }
if ($Into.StartsWith('-') -or $Into -match '[\x00-\x20]') { Stop-With 2 "REFUSED: invalid -Into '$Into'" }
if ((Invoke-Git '.' @('check-ref-format', '--branch', $Into)).Code -ne 0) { Stop-With 2 "REFUSED: invalid -Into '$Into'" }
if ([string]::Equals($Into, 'main', [StringComparison]::OrdinalIgnoreCase)) { Stop-With 2 'REFUSED: -Into main: main advances only through scripts/close-task.ps1 and the publish PR' }
if ($Worktree.IndexOf([char]0) -ge 0) { Stop-With 2 'REFUSED: invalid -Worktree' }
$wt = Get-NormPath ([IO.Path]::Combine((Get-Location).ProviderPath, $Worktree))
if (-not (Test-Path -LiteralPath $wt -PathType Container)) { Stop-With 2 "REFUSED: worktree not found: $wt" }

$msgText = ''
if ($Message) {
    if ($Message.IndexOf([char]0) -ge 0) { Stop-With 2 'REFUSED: -Message contains NUL' }
    $isFile = $false
    try { $isFile = ($Message.Length -lt 1024 -and (Test-Path -LiteralPath $Message -PathType Leaf)) } catch { $isFile = $false }
    if ($isFile) {
        $msgPath = Get-NormPath ([IO.Path]::Combine((Get-Location).ProviderPath, $Message))
        if ((Get-Item -LiteralPath $msgPath).Length -gt $MaxMessageFileBytes) { Stop-With 2 "REFUSED: -Message file larger than $MaxMessageFileBytes bytes" }
        try { $msgText = [IO.File]::ReadAllText($msgPath, $utf8) } catch { Stop-With 2 'REFUSED: -Message file unreadable' }
        $msgText = $msgText.TrimStart([char]0xFEFF)
    }
    else { $msgText = $Message }
    if ($msgText.IndexOf([char]0) -ge 0) { Stop-With 2 'REFUSED: -Message contains NUL' }
    if ($msgText.Length -gt $MaxMessageChars) { Stop-With 2 "REFUSED: -Message longer than $MaxMessageChars characters" }
    $msgText = ($msgText -replace "`r`n", "`n" -replace "`r", "`n").Trim()
    if (-not $msgText) { Stop-With 2 'REFUSED: -Message is empty' }
}

# ---- repository state ----
# Asked to git, not compared as strings (8.3 short names, symlinks and slash style differ between git and .NET).
$prefix = Get-Value $wt @('rev-parse', '--show-prefix') 'not a git worktree'
if ($prefix) { Stop-With 2 "REFUSED: -Worktree is not the top of a worktree (inside it: $prefix)" }
if (-not (Test-Path -LiteralPath (Join-Path $wt '.git') -PathType Leaf)) { Stop-With 2 'REFUSED: -Worktree is the main checkout, not a linked task worktree' }
$list = Invoke-Git $wt @('worktree', 'list', '--porcelain')
$firstWt = @($list.Out | Where-Object { $_ -like 'worktree *' } | Select-Object -First 1)
if ($list.Code -ne 0 -or $firstWt.Count -eq 0) { Stop-With 2 'REFUSED: cannot list worktrees' }
$root = Get-NormPath ($firstWt[0].Substring(9))
if ([string]::Equals($root, $wt, [StringComparison]::OrdinalIgnoreCase)) { Stop-With 2 'REFUSED: -Worktree is the main checkout, not a task worktree' }
$task = Get-Value $wt @('symbolic-ref', '--short', '-q', 'HEAD') 'worktree HEAD is detached'
if ($task -eq $Into) { Stop-With 2 "REFUSED: the worktree is on -Into ($Into) itself" }
$intoRef = "refs/heads/$Into"
$null = Get-Value $root @('rev-parse', '--verify', '--quiet', $intoRef) "branch $Into does not exist"
if ((Get-Value $wt @('status', '--porcelain', '--untracked-files=all') 'worktree status failed')) { Stop-With 2 'REFUSED: worktree has uncommitted or untracked changes' }
$rootBranch = (Invoke-Git $root @('symbolic-ref', '--short', '-q', 'HEAD')).Text
if ($rootBranch -ne $Into) { Stop-With 2 "REFUSED: main checkout is on '$rootBranch', not on $Into" }
if ((Get-Value $root @('status', '--porcelain', '--untracked-files=normal') 'main checkout status failed')) { Stop-With 2 'REFUSED: main checkout has uncommitted or untracked changes' }
$base = Get-Value $wt @('merge-base', $intoRef, 'HEAD') "no merge-base with $Into"
$origTip = Get-Value $wt @('rev-parse', 'HEAD') 'cannot read the task tip'
$count = [int](Get-Value $wt @('rev-list', '--count', "$base..HEAD") 'cannot count task commits')
if ($count -lt 1) { Stop-With 2 "REFUSED: $task has no commits beyond the merge-base with $Into" }

# ---- push pre-checks (nothing changed yet) ----
$remoteTip = ''
$trustedTip = ''
if ($Push) {
    if (-not $NoSecretScan) {
        $glCmd = Get-Command $GitleaksCmd -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $glCmd) { Stop-With 2 "REFUSED: -Push needs gitleaks ($GitleaksCmd not found); pass -NoSecretScan to push unscanned" }
        $script:gitleaksExe = $glCmd.Source
        if (-not $script:gitleaksExe) { $script:gitleaksExe = $glCmd.Name }
        # SCAN2 guard: this script's own copy, dot-sourced; unavailable (missing, or Windows PowerShell only) = refused
        $guardPath = Join-Path $PSScriptRoot 'scan-range-guard.ps1'
        if (-not (Test-Path -LiteralPath $guardPath -PathType Leaf)) { Stop-With 2 'REFUSED: scripts/scan-range-guard.ps1 is missing (fail closed, nothing changed)' }
        $guardError = ''
        try { . $guardPath } catch { $guardError = $_.Exception.Message }
        if ($guardError -or -not (Get-Command Test-ScanRange -CommandType Function -ErrorAction SilentlyContinue)) {
            Stop-With 2 "REFUSED: scan-range guard not loadable here (it requires Windows PowerShell): $(($guardError -split "`n")[0]) (nothing changed)"
        }
    }
    $ls = Invoke-Git $root @('ls-remote', '--', 'origin', $intoRef)
    if ($ls.Code -ne 0) { Stop-With 1 "FAILED cannot read origin/$Into ($($ls.Text)); nothing changed" }
    $hit = @($ls.Out | Where-Object { $_ -match "^([0-9a-f]{40})\s+$([regex]::Escape($intoRef))$" } | Select-Object -First 1)
    if ($hit.Count -eq 0 -and -not $NoSecretScan) { Stop-With 2 "REFUSED: origin has no $Into, so there is no published base to scan from (nothing changed)" }
    if (-not $NoSecretScan) {
        # trusted scan config: origin/main, never a branch this script (or an earlier -NoSecretScan push) can write
        $lm = Invoke-Git $root @('ls-remote', '--', 'origin', 'refs/heads/main')
        $mHit = @($lm.Out | Where-Object { $_ -match '^([0-9a-f]{40})\s+refs/heads/main$' } | Select-Object -First 1)
        if ($lm.Code -ne 0 -or $mHit.Count -eq 0) { Stop-With 2 'REFUSED: cannot read origin/main (the trusted scan config); nothing changed' }
        $trustedTip = $mHit[0].Substring(0, 40)
        $fm = Invoke-Git $root @('fetch', '-q', '--', 'origin', 'refs/heads/main')
        if ($fm.Code -ne 0 -or (Invoke-Git $root @('cat-file', '-e', "$trustedTip^{commit}")).Code -ne 0) { Stop-With 1 'FAILED cannot fetch origin/main; nothing changed' }
    }
    if ($hit.Count -gt 0) {
        $remoteTip = $hit[0].Substring(0, 40)
        $f = Invoke-Git $root @('fetch', '-q', '--', 'origin', $intoRef)
        if ($f.Code -ne 0 -or (Invoke-Git $root @('cat-file', '-e', "$remoteTip^{commit}")).Code -ne 0) { Stop-With 1 "FAILED cannot fetch origin/$Into; nothing changed" }
        if ((Invoke-Git $root @('merge-base', '--is-ancestor', $remoteTip, $intoRef)).Code -ne 0) { Stop-With 1 "FAILED origin/$Into ($(Short $remoteTip)) is not an ancestor of local $Into (diverged); nothing changed, never forced" }
    }
}

# Raw git runner for the scan guard (same contract as close-task's Invoke-GitRaw): stdout read as UTF-8 and split on LF/CRLF
# only (never on a lone CR), capped at 8 MB with Truncated = $true when cut or incomplete.
function ConvertTo-RawArg([string]$a) {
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
function Invoke-GitRaw([string]$dir, [string[]]$gitArgs) {
    $fail = [pscustomobject]@{ Code = -1; Out = @(); Truncated = $true }
    $gitCmd = Get-Command git -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $gitCmd) { return $fail }
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $gitCmd.Source
    $psi.Arguments = (@(@('-C', $dir) + $gitArgs | ForEach-Object { ConvertTo-RawArg ([string]$_) }) -join ' ')
    $psi.WorkingDirectory = $dir
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = $utf8
    $psi.StandardErrorEncoding = $utf8
    $p = $null
    try { $p = [Diagnostics.Process]::Start($psi) } catch { return $fail }
    try {
        $tOut = $p.StandardOutput.ReadToEndAsync()
        $tErr = $p.StandardError.ReadToEndAsync()
        try { $p.StandardInput.Close() } catch { }
        if (-not $p.WaitForExit(600000)) { try { $p.Kill() } catch { }; [void]$p.WaitForExit(5000); return $fail }
        $o = ''; $complete = $false
        try { if ($tOut.Wait(10000)) { $o = $tOut.Result; $complete = $true } } catch { }
        try { [void]$tErr.Wait(1000) } catch { }
        $over = ($o.Length -gt 8MB)
        if ($over) { $o = $o.Substring(0, 8MB) }
        $code = -1
        if (-not $over) { try { $code = $p.ExitCode } catch { $code = -1 } }
        return [pscustomobject]@{ Code = $code; Out = @($o -split "`r?`n" | Where-Object { $_ -ne '' }); Truncated = ($over -or -not $complete) }
    }
    finally { try { $p.Dispose() } catch { } }
}

# Scans <base>..<tip> on a throwaway --no-checkout clone of the main checkout (no .gitleaks.toml/.gitleaksignore of the task
# tree exists there; gitleaks runs with the temp dir as working directory). .gitleaks.toml and .gitleaksignore come from
# <configRef> (origin/main) only. Returns '' when clean,
# else one line (never the content of a scanned line).
function Test-Leaks([string]$base, [string]$tip, [string]$configRef) {
    $dir = Join-Path ([IO.Path]::GetTempPath()) ('integrate-task-gl-' + [Guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
        $clone = Join-Path $dir 'scan'
        $cfg = Join-Path $dir 'gitleaks.toml'
        $text = "[extend]`nuseDefault = true`n"
        if ((Invoke-Git $root @('cat-file', '-e', "${configRef}:.gitleaks.toml")).Code -eq 0) {
            $show = Invoke-GitRaw $root @('show', "${configRef}:.gitleaks.toml")
            if ($show.Code -ne 0 -or $show.Truncated) { return 'cannot read the published .gitleaks.toml' }
            $text = ($show.Out -join "`n") + "`n"
        }
        [IO.File]::WriteAllText($cfg, $text, $utf8)
        $ignoreDir = Join-Path $dir 'trusted-ignore'
        New-Item -ItemType Directory -Path $ignoreDir -Force | Out-Null
        if ((Invoke-Git $root @('cat-file', '-e', "${configRef}:.gitleaksignore")).Code -eq 0) {
            $ign = Invoke-GitRaw $root @('show', "${configRef}:.gitleaksignore")
            if ($ign.Code -ne 0 -or $ign.Truncated) { return 'cannot read the trusted .gitleaksignore' }
            [IO.File]::WriteAllText((Join-Path $ignoreDir '.gitleaksignore'), (($ign.Out -join "`n") + "`n"), $utf8)
        }
        if ((Invoke-Git $dir @('clone', '--quiet', '--no-checkout', '--', $root, $clone)).Code -ne 0) { return 'cannot create the scan clone' }
        $runner = { param([string]$d, [string[]]$a) Invoke-GitRaw $d $a }
        $guard = [string](Test-ScanRange -GitRunner $runner -Dir $clone -Base $base -Tip $tip)
        if ($guard) { return $guard }
        $prev = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        Push-Location -LiteralPath $dir
        try { $null = @(& $script:gitleaksExe 'detect' '--source' $clone "--log-opts=-m $base..$tip" '--config' $cfg '--gitleaks-ignore-path' $ignoreDir '--no-banner' '--redact' '--ignore-gitleaks-allow' 2>&1); $code = $LASTEXITCODE }
        catch { $code = -1 }
        finally { Pop-Location; $ErrorActionPreference = $prev }
        if ($code -ne 0) { return "gitleaks exit $code (findings or scan error)" }
        return ''
    }
    finally { if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue } }
}

# ---- message ----
$subjects = @((Get-Value $wt @('log', '--reverse', '--format=%s', "$base..HEAD") 'cannot read task subjects') -split "`n")
if (-not $msgText) { $msgText = $subjects[0].Trim() }
$trailerOut = Get-Value $wt @('log', '--reverse', '--format=%(trailers:key=Co-Authored-By,key=Claude-Session,unfold)', "$base..HEAD") 'cannot read trailers'
$msgLines = @($msgText -split "`n" | ForEach-Object { $_.Trim() })
$trailers = New-Object System.Collections.Generic.List[string]
foreach ($t in ($trailerOut -split "`n")) {
    $t = $t.Trim()
    if ($t -notmatch '^(Co-Authored-By|Claude-Session):\s*\S' -or $t -match '[\x00-\x1f]') { continue }
    $dup = $false
    foreach ($seen in @($trailers) + $msgLines) { if ([string]::Equals($seen, $t, [StringComparison]::OrdinalIgnoreCase)) { $dup = $true } }
    if (-not $dup) { $trailers.Add($t) }
}
$final = $msgText
if ($trailers.Count -gt 0) {
    $paragraphs = $msgText -split "`n\s*`n"
    $lastPara = @($paragraphs[-1] -split "`n")
    $isTrailerBlock = ($paragraphs.Count -gt 1 -and @($lastPara | Where-Object { $_ -notmatch '^[A-Za-z][A-Za-z0-9-]*:\s' }).Count -eq 0)
    $sep = "`n`n"
    if ($isTrailerBlock) { $sep = "`n" }
    $final = $msgText + $sep + ($trailers -join "`n")
}
$msgFile = Join-Path ([IO.Path]::GetTempPath()) ("integrate-task-msg-{0}.txt" -f [Guid]::NewGuid().ToString('N'))
[IO.File]::WriteAllText($msgFile, $final + "`n", $utf8)

try {
    # ---- 1. squash ----
    $r = Invoke-Git $wt @('reset', '-q', '--soft', $base)
    if ($r.Code -eq 0) { $r = Invoke-Git $wt @('commit', '-q', '--cleanup=whitespace', '-F', $msgFile) }
    if ($r.Code -ne 0) {
        $null = Invoke-Git $wt @('reset', '-q', '--soft', $origTip)
        Stop-With 1 "FAILED squash ($($r.Text)); $task restored to $(Short $origTip)"
    }
    $squash = (Invoke-Git $wt @('rev-parse', 'HEAD')).Text
    Write-Output "SQUASH $count commit(s) -> $(Short $squash)"

    # ---- 2. rebase ----
    $r = Invoke-Git $wt @('rebase', '-q', $intoRef)
    if ($r.Code -ne 0) {
        $null = Invoke-Git $wt @('rebase', '--abort')
        $null = Invoke-Git $wt @('reset', '-q', '--soft', $origTip)
        $now = (Invoke-Git $wt @('rev-parse', 'HEAD')).Text
        Stop-With 1 "CONFLICT rebase onto $Into aborted; $task at $(Short $now) (original $(Short $origTip))"
    }
    $rebased = (Invoke-Git $wt @('rev-parse', 'HEAD')).Text
    Write-Output "REBASE onto $Into -> $(Short $rebased)"

    # ---- 2b. secret scan of exactly what will be pushed ----
    if ($Push -and -not $NoSecretScan) {
        $why = Test-Leaks $remoteTip $rebased $trustedTip
        if ($why) {
            $null = Invoke-Git $wt @('reset', '-q', '--keep', $origTip)
            $now = (Invoke-Git $wt @('rev-parse', 'HEAD')).Text
            Write-Output "LEAKS refused: $why"
            Stop-With 1 "FAILED secret scan; nothing merged or pushed; $task at $(Short $now) (original $(Short $origTip))"
        }
        Write-Output "LEAKS none ($(Short $remoteTip)..$(Short $rebased))"
    }

    # ---- 3. fast-forward ----
    Set-Location -LiteralPath $root
    $r = Invoke-Git $root @('merge', '-q', '--ff-only', $rebased)
    $rootHead = (Invoke-Git $root @('rev-parse', 'HEAD')).Text
    if ($r.Code -ne 0 -or $rootHead -ne $rebased) { Stop-With 1 "FAILED ff-only merge of $(Short $rebased) into $Into ($($r.Text))" }
    Write-Output "MERGE ff $Into -> $(Short $rebased)"

    # ---- 4. push (never forced) ----
    if ($Push) {
        $r = Invoke-Git $root @('push', '-q', 'origin', "${rebased}:$intoRef")
        if ($r.Code -ne 0) { Stop-With 1 "FAILED push origin $Into (not forced; worktree and branch kept): $($r.Text)" }
        Write-Output "PUSH origin $Into $(Short $rebased)"
        if ($NoSecretScan) { Write-Output 'WARN: pushed without gitleaks (-NoSecretScan)' }
    }

    # ---- 5. cleanup ----
    $r = Invoke-Git $root @('worktree', 'remove', $wt)
    if ($r.Code -ne 0) { Stop-With 1 "FAILED worktree remove ${wt}: $($r.Text)" }
    Write-Output "REMOVED worktree $wt"
    if ($KeepBranch) { Write-Output "KEPT branch $task" }
    else {
        $tip = (Invoke-Git $root @('rev-parse', '--verify', '--quiet', "refs/heads/$task")).Text
        if ($tip -ne $rebased) { Stop-With 1 "FAILED $task moved to $(Short $tip) after the merge; not deleted" }
        $r = Invoke-Git $root @('branch', '-D', $task)
        if ($r.Code -ne 0) { Stop-With 1 "FAILED branch -D ${task}: $($r.Text)" }
        Write-Output "DELETED branch $task"
    }
    Write-Output "INTEGRATED $(Short $rebased)"
    exit 0
}
finally {
    Remove-Item -LiteralPath $msgFile -Force -ErrorAction SilentlyContinue
}
