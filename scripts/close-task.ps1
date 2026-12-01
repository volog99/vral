#Requires -PSEdition Desktop
<#
.SYNOPSIS
  One-call task closer (PROTOCOL.md section 4, AUTO1-B2): checks, gitleaks over main..branch, `git merge --no-ff`,
  `verify.ps1 -SkipIfGated` + gate-summary, worktree/branch removal, status.ps1, optional push, token report, ledger entry.
  Replaces scripts/task-close.ps1. No AI: every step is a deterministic script.

.DESCRIPTION
  Runs from anywhere; operates on -Repo (default: the parent of scripts/, which must be the MAIN checkout, on main). -Repo must be the
  repository holding this script (same git common dir, PERMASK1FIX4), else exit 2: a foreign repo's scripts/verify.ps1 never runs.
  It stops at the FIRST failing check with ONE line `STOP <code> <reason>`; up to the merge nothing is changed.
    exit 0  closed (last line `CLOSED <Id> merge <hash> gate <log>`)
    exit 2  usage: bad id/branch/option, -Repo is not the main checkout, no/several task/<Id>-* branches, no origin for -Push
    exit 4  not mergeable: main moved (branch not based on main's tip), no commits ahead, merge failed (aborted, main unchanged),
            origin/main not an ancestor of main (-Push), the branch tree has paths that collide case-insensitively, or main is
            dirty right after the merge (STOP 4 + revert hint, nothing deleted)
    exit 10 dirty: main or the branch worktree has changes or untracked files (never stashed), main not on `main`, the branch's
            `status.ps1 -Check` is stale (main's script on an export of the branch tip; run status.ps1 and commit on the branch), or another close-task holds the lock
            (<git-common-dir>/ryzhuk-close-task.lock)
    exit 11 gitleaks found something, failed, or is not on PATH (fail closed)
    exit 12 no independent review: every -Reviews file must exist and be non-empty (DEC-005)
    exit 13 red gate after the merge: main KEEPS the merge (prints the hash and the revert command), branch and worktree stay;
            never auto-reverted, never pushed; also when the merge touches (case-insensitively) a gate script: verify, status,
            gate-summary, gate-ledger, lint-tests, select-tests, coverage-gate or any scripts/*.ps1 named in main's verify.ps1
            (the gate is then not run: `gate scripts changed, gate by hand`); also when verify prints GATE SKIP for a tree that
            was not listed in <git-common-dir>/ryzhuk-gated-trees before the close started
    exit 14 ledger tooling missing (before the merge) or ledger-entry.py failed (after it)
    exit 1  cleanup (worktree remove / branch -d) or -Push failed after the merge (details in the STOP line)
  The gitleaks config is read from main's tree BEFORE the merge (`.gitleaks.toml`, else built-in defaults); the scan runs on a
  throwaway `git clone --no-checkout`, so a branch can neither supply its own config nor a .gitleaksignore.
  SCAN2: before gitleaks (also in -DryRun and on the -Push scan) scripts/scan-range-guard.ps1 refuses with exit 11 a range in which any
  commit adds gitleaks' inline allow marker on a line (any case) or changes a `.gitleaks*` path (any depth, any case, also a deletion), and
  a marker-related diff over 4 MB. There is NO override flag: the owner changes those files outside the closer (merge and push by hand).
  Both gitleaks calls pass --ignore-gitleaks-allow (the marker is never honoured); the guard reads git's raw stdout (lines split on LF/CRLF only,
  as git and gitleaks do) and refuses a truncated or over-long result.
  -Push: origin/main must be an ancestor of main (checked before the merge); after the green gate: gitleaks origin/main..HEAD, then (SYNC3,
  origin/main is protected: PR + required checks, no direct push) scripts/publish-main-pr.ps1 -Sha <merge commit> pushes the scanned tip to
  `publish/main-<sha12>` (plain, never forced) and opens/reuses a PR with auto-merge (or prints `PR NEEDED <compare URL>` without gh); the
  output line is `PUBLISHED pr <hash> ...`. Then the remote task branch is deleted only with --force-with-lease on the merged tip.
  PROC-AUTO1-C (cleanup after the merge): if `git branch -d` refuses a branch that IS an ancestor of main (typically origin/<branch> is behind the tip) and
  it is checked out nowhere, it is deleted leased on the verified tip (`OK branch cleaned (ancestor of main)`, audited); a non-ancestor keeps STOP 1.
  A locked worktree whose lock names a pid that is not running is unlocked and removed (own worktree, and other clean worktrees of merged task/*
  branches); a live pid, a lock without a readable pid and a dirty tree are left alone. The leased delete of origin/<branch> also accepts an older
  remote tip that main contains. Pushing stays with -Push only. Proof: scripts/tests/close-task-stop1-selftest.ps1.
  -DryRun runs every read-only check (including gitleaks) and prints WOULD lines; it changes nothing.
  GATE3 RETIRED (process v2 stage 8): gate-tier.ps1 is removed, the legacy close always runs the full gate. Historical text: after the merge scripts/gate-tier.ps1 (this running copy; a merge that changes it is refused with exit 13
  like any gate script) classifies the merged diff. `TIER high` (security/gate areas, > 400 src lines) and `TIER full` (anything unsure, an unreadable
  classifier) run the unchanged `verify.ps1 -SkipIfGated` full gate. `TIER low` (docs, non-gate scripts, android, panel, tests-only) runs
  `verify.ps1 -Stage build`, `-Stage fast -NoRestore` and, if a touched test file holds Slow classes, `-Stage test -NoRestore -Filter <those classes>`,
  each judged by gate-summary.ps1, and prints `GATE TIER low: build+fast+slow-touched PASS`; a low close does NOT record the tree in ryzhuk-gated-trees
  (only a full gate does): the idle gate bot (scripts/tools-mirror/gate_idle.py, once armed) later gates any clean main tree that is not recorded there,
  so a low-closed tree gets its full gate when the machine is idle; until then it is ungated. src/Ryzhuk.Assistant.Api/Panels/*Panel.cs and docs/process/FLAKY.txt
  are not low (FLAKY.txt is tier high but a docs-only diff still takes verify's -SkipIfGated docs skip and is never recorded: the bot then tries twice
  and logs "gate by hand"). A low diff that is docs-only in verify.ps1's sense keeps the old `-SkipIfGated` path. -FullGate forces the full gate whatever the tier.
  A failing low stage is exit 13 like a red full gate. From the merge until the close ends the task is in the bot-busy state `gate` (low build/fast
  stages hold no machine lock); any exit after the merge (STOP, push problem exit 11/1, unhandled error) moves it to `unita`, a green close to `chiusa`; a killed close leaves it in `gate`.
  Exit 13 `gate scripts changed` also appends the merged tree to <git-common-dir>/ryzhuk-manual-gate: the bot never runs branch-authored gate scripts
  unattended and waits until that tree is in ryzhuk-gated-trees (gated by hand).
  Other optional parameters (tests, non-default locations): -Chain, -LedgerEntry, -TokenReport, -AuditLog, -Stato, -StatoDir.
  HARDEN1: -LedgerEntry, -TokenReport and -Stato name a program that is RUN (`python -I <file>`), so each must be a real file (no `..`,
  no reparse point, drive-letter absolute) inside the trusted tools dir <OS user profile>\.claude\tools\ with the leaf ledger-entry.py /
  token_report.py / stato.py; anything else is refused with exit 2 before any lock, merge, push or deletion. The only exception is a
  self-test seam: with RYZHUK_SELFTEST=1 in the environment a path under $env:TEMP is also accepted (any leaf name). The trusted dir comes
  from the OS profile folder, not from %USERPROFILE%, so a spoofed environment cannot redirect it.
  HARDEN1 (write targets): -AuditLog, -Ledger and -StatoDir get the same containment (drive-letter absolute, no `..`, no 8.3 name, no
  reparse point, outside the repo, its git dir and the task worktree) plus a FIXED leaf (close-task.log / ledger.md) and must lie in
  <OS user profile>\.claude\tools\sessions (the seam: RYZHUK_SELFTEST=1 and a path under $env:TEMP). Refused with exit 2 before any effect.
  The audit target is re-validated at every write and the canonical path is the one written; the text written to the log has the shell
  characters & ; | < > ^ % and the backtick replaced by `_`, so even a misplaced log holds no chainable command.
  -Push runs `git push` (via publish-main-pr.ps1) from inside this script: it is NOT covered by the `git push *` ask rule of .claude/settings.json (a permission rule
  matches the command line the agent types, not what a script it allows spawns). Whoever allows close-task.ps1 allows its push; policy unchanged.
  Pipeline state (PROCESSO.md section 7): through `stato.py` (-Stato, default <sessions dir>/stato.py; -StatoDir sets RYZHUK_STATO_DIR) the
  task is moved to `unita` (with the merge hash) right after the merge, and to `chiusa` (with the gate log) right before the CLOSED line;
  an unknown task is added first and walked through the legal steps. If ledger-entry.py fails after the merge the task is still moved to
  `chiusa` with the note `ledger-da-riparare` (exit 14). All stato calls are best effort: a failure prints one `WARN stato: ...` line and
  never changes the exit code; -DryRun never calls stato.py.
  -Reviews takes paths separated by commas (`-File` does not split arrays). With -Area every review must be
  %USERPROFILE%\.claude\tools\sessions\briefs\<Id>\review-<Id>-<reviewer>.md (a different name is exit 12 here; rz exit 23 also
  checks the real path, exactly one `Verdict: APPROVE` line and `Head: <task branch sha>`). Every outcome is appended to the audit log
  (-AuditLog, default close-task.log next to the ledger); a failing audit write only prints `WARN audit`, never changes the verdict.

.EXAMPLE
  powershell -NoProfile -File scripts/close-task.ps1 -Id AUTO1 -Reviews C:\jobs\AUTO1\review.md -DryRun
#>
param(
    [string]$Id = '',
    [string]$Branch = '',
    [string]$Title = '',
    [string[]]$Reviews = @(),
    [string]$Repo = '',
    [string]$SessionJsonl = '',
    [string]$PrevCheck = '',
    [string]$Ledger = '',
    [string]$Chain = '',
    [string]$LedgerEntry = '',
    [string]$TokenReport = '',
    [string]$AuditLog = '',
    [string]$Stato = '',
    [string]$StatoDir = '',
    [switch]$DryRun,
    [switch]$Push,
    [switch]$FullGate,
    [string]$Area,
    [switch]$LegacyMain
)

# process v2 stage 3: -Area <area> hands the task to the area batch (`rz batch merge <Id> <Area>`, scripts/rz/modules/gate.py:
# proof of green, overlap and build checks; the gate and the merge into main come later with `rz batch close <area>`). Its exit
# code is passed through. -LegacyMain (and, until the stage 8 switch, a call without -Area) keeps the close into main below unchanged.
# Proof: scripts/tests/close-task-batch-selftest.ps1.
if ($PSBoundParameters.ContainsKey('Area')) {
    $why = ''
    # -Reviews is forwarded (comma-separated, as below: `-File` does not split arrays); rz checks every file (gate.py exit 23)
    $batchReviews = @($Reviews | ForEach-Object { "$_" -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
    if ($LegacyMain) { $why = '-Area (batch merge) and -LegacyMain exclude each other' }
    elseif ($DryRun -or $Push -or $FullGate) { $why = '-Area takes only -Id and -Reviews (dry run: rz batch close <area> --dry-run)' }
    elseif (@('backend', 'pannello', 'script', 'doc', 'sicurezza') -cnotcontains $Area) { $why = 'bad -Area (backend|pannello|script|doc|sicurezza)' }
    elseif ($Id -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9._-]{0,39}\z' -or $Id.Contains('..')) { $why = 'bad -Id' }
    elseif ($batchReviews.Count -gt 10) { $why = 'at most 10 -Reviews files' }
    elseif (@($batchReviews | Where-Object { $_.Length -gt 1024 -or $_.IndexOfAny([char[]]"`0`r`n") -ge 0 -or $_.StartsWith('-') }).Count -gt 0) { $why = 'bad -Reviews path' }
    if (-not $why -and $batchReviews.Count -eq 0) {
        Write-Output 'STOP 12 no review: -Area needs -Reviews <review file(s)> (independent review is mandatory, DEC-005)'; exit 12
    }
    # early, readable refusal of a review not named for the task (rz re-checks it all: real path in the task's briefs dir,
    # one `Verdict: APPROVE` line, `Head: <task sha>`; exit 23)
    if (-not $why) {
        $nameRx = '\Areview-' + [regex]::Escape($Id) + '-[^\\/:*?"<>|]+\.md\z'
        $badName = @($batchReviews | Where-Object { $leaf = Split-Path -Leaf $_; $leaf -cnotmatch $nameRx -or $leaf.ToLowerInvariant().EndsWith('.prompt.md') })
        if ($badName.Count -gt 0) {
            Write-Output "STOP 12 no review: review files are review-$Id-<reviewer>.md in the task's briefs dir (%USERPROFILE%\.claude\tools\sessions\briefs\$Id), not $(Split-Path -Leaf $badName[0])"; exit 12
        }
    }
    $rzDir = Join-Path $PSScriptRoot 'rz'
    $py = Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $why -and -not $py) { $why = 'python not found on PATH' }
    if (-not $why -and -not (Test-Path -LiteralPath (Join-Path $rzDir '__main__.py') -PathType Leaf)) { $why = 'scripts/rz not found' }
    if ($why) { Write-Output "STOP 2 usage: $why"; exit 2 }
    $rzArgs = @('-I', $rzDir, 'batch', 'merge', $Id, $Area, '--reviews') + @($batchReviews | ForEach-Object { if ([IO.Path]::IsPathRooted($_)) { $_ } else { Join-Path (Get-Location).ProviderPath $_ } })
    & $py.Source $rzArgs
    exit $LASTEXITCODE
}

$ErrorActionPreference = 'Stop'
$env:GIT_TERMINAL_PROMPT = '0'
try { [Console]::OutputEncoding = New-Object Text.UTF8Encoding($false) } catch { }
$utf8 = New-Object Text.UTF8Encoding($false)
$mainName = 'main'
$remote = 'origin'
$script:lockPath = ''
$script:gateHeld = $false
# GATE3 review fix round 2: an unhandled terminating error after the merge also releases `gate` (best effort), then the error goes on (break, never continue)
trap {
    if ($script:gateHeld) { try { $script:gateHeld = $false; Move-Stato 'unita' -merge $mergeHash } catch { } }
    break
}
$script:mainRepo = ''
$script:commonDir = ''
$home1 = if ($env:USERPROFILE) { $env:USERPROFILE } else { $env:HOME }
$sessionsDir = if ($home1) { Join-Path $home1 '.claude/tools/sessions' } else { '' }
# HARDEN1: which tool paths the caller named (they are validated strictly); defaults that do not exist are left to the old "missing" handling
$toolGiven = @{ LedgerEntry = [bool]$LedgerEntry; TokenReport = [bool]$TokenReport; Stato = [bool]$Stato }
if (-not $Stato -and $sessionsDir) { $Stato = Join-Path $sessionsDir 'stato.py' }
if (-not $LedgerEntry -and $sessionsDir) { $LedgerEntry = Join-Path $sessionsDir 'ledger-entry.py' }
if (-not $TokenReport -and $home1) { $TokenReport = Join-Path $home1 '.claude/tools/token-report/token_report.py' }

# ---------------------------------------------------------------- helpers
function Test-PathUnder([string]$path, [string]$root) {
    $r = $root.TrimEnd('\', '/') + '\'
    $p = $path.TrimEnd('\', '/') + '\'
    return $p.StartsWith($r, [StringComparison]::OrdinalIgnoreCase)
}
# True if any EXISTING component of the full path (drive root down) is a reparse point (junction, symlink, OS compatibility junction such
# as C:\Documents and Settings): stops at the first missing component. A candidate with no reparse components cannot alias the repo,
# the common dir or the worktree, so the lexical checks against those three paths stay sound without resolving them too.
function Test-HasReparseComponent([string]$full) {
    $cur = $full.Substring(0, 3)
    foreach ($seg in $full.Substring(3).Split([char[]]@('\', '/'), [StringSplitOptions]::RemoveEmptyEntries)) {
        $cur = Join-Path $cur $seg
        try { $attr = [IO.File]::GetAttributes($cur) } catch { return $false }
        if (($attr -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $true }
    }
    return $false
}
# The trusted tools dir comes from the OS (known folder), never from %USERPROFILE%, which a caller can set.
function Get-TrustedToolsDir {
    try { $up = [Environment]::GetFolderPath('UserProfile') } catch { $up = '' }
    if (-not $up -or $up -cnotmatch '\A[A-Za-z]:[\\/]') { return '' }
    return [IO.Path]::GetFullPath((Join-Path $up '.claude\tools')).TrimEnd('\', '/')
}
# Self-test seam: honoured only with RYZHUK_SELFTEST exactly '1' AND a path under the (non-reparse) %TEMP%.
function Test-SelftestSeam([string]$full) {
    if ($env:RYZHUK_SELFTEST -cne '1') { return $false }
    $t = $env:TEMP
    if (-not $t -or $t -cnotmatch '\A[A-Za-z]:[\\/]') { return $false }
    try { $tf = [IO.Path]::GetFullPath($t) } catch { return $false }
    if (Test-HasReparseComponent $tf) { return $false }
    return (Test-PathUnder $full $tf)
}
# roots that no data path may lie in: the main checkout, its git dir and (once known) the task worktree
$script:excludeRoots = @()
# -AuditLog / -Ledger / -StatoDir are WRITE targets. Accepted: drive-letter absolute, no .. segment, no 8.3 name, no reparse point, outside
# the excluded roots, and inside <OS profile>\.claude\tools\sessions (or, self-test seam, under %TEMP%); a file also needs the fixed leaf.
# Returns { Path = canonical path used from here on; Err = '' or the usage message }. Never prints, never stops: callers decide.
function Test-DataPath([string]$name, [string]$value, [string]$leaf, [switch]$AsDir) {
    $res = [pscustomobject]@{ Path = ''; Err = '' }
    if (-not $value) { $res.Err = "usage: -$name is empty"; return $res }
    if ($value.IndexOf([char]0) -ge 0 -or $value -cnotmatch '\A[A-Za-z]:[\\/]') {
        $res.Err = "usage: -$name must be a rooted drive-letter path (X:\...), got a relative, drive-relative, UNC or device-prefixed value"; return $res
    }
    if (@($value.Split([char[]]@('\', '/')) | Where-Object { $_ -ceq '..' }).Count -gt 0) { $res.Err = "usage: -$name must not contain a .. segment"; return $res }
    if ($value -match '~\d') { $res.Err = "usage: -$name must not contain an 8.3 short-name segment (~<digit>)"; return $res }
    try { $full = [IO.Path]::GetFullPath($value) } catch { $res.Err = "usage: -$name is not a valid path"; return $res }
    if ($full.Length -gt 240) { $res.Err = "usage: -$name is too long"; return $res }
    if (Test-HasReparseComponent $full) { $res.Err = "usage: -$name must not pass through a junction, symlink or other reparse point"; return $res }
    try {
        # (a -StatoDir that is a file stays the old best-effort "WARN stato" case: stato.py just fails there)
        if (-not $AsDir) {
            if (Test-Path -LiteralPath $full -PathType Container) { $res.Err = "usage: -$name is a directory, not a file"; return $res }
            if ((Split-Path -Leaf $full) -ine $leaf) { $res.Err = "usage: -$name must be named $leaf"; return $res }
        }
    }
    catch { $res.Err = "usage: -$name is not a valid path"; return $res }
    foreach ($root in $script:excludeRoots) {
        if ($root -and (Test-PathUnder $full $root)) { $res.Err = "usage: -$name must be outside the repository, the git directory and the task worktree"; return $res }
    }
    if (-not (Test-SelftestSeam $full)) {
        $tt = Get-TrustedToolsDir
        if (-not $tt) { $res.Err = "usage: -$name refused: the trusted tools dir cannot be determined"; return $res }
        $trusted = Join-Path $tt 'sessions'
        if (-not (Test-PathUnder $full $trusted)) { $res.Err = "usage: -$name must be inside the trusted sessions dir ($trusted)"; return $res }
    }
    $res.Path = $full
    return $res
}

function Clean-Text([string]$s, [int]$max) {
    if ($null -eq $s) { return '' }
    $t = [regex]::Replace($s, '[\x00-\x1f\x7f\u0085\u2028\u2029\ufeff]', ' ')
    $t = [regex]::Replace($t, '(?i)\b(token|secret|password|passwd|api[_-]?key)(\s*[=:]\s*)\S+', '$1$2[REDACTED]')
    $t = [regex]::Replace($t, '\b(?:sk|ghp|gho|ghs|github_pat|xox[a-z]|AKIA)[-_A-Za-z0-9]{16,}', '[REDACTED]')
    $t = [regex]::Replace($t, '#{2,}', '#')
    $t = ([regex]::Replace($t, '\s+', ' ')).Trim()
    if ($t.Length -gt $max) { $t = $t.Substring(0, $max).Trim() }
    return $t
}

# Where the audit record goes: the explicit -AuditLog, else close-task.log beside the (valid) ledger, else in the sessions dir. The target is
# validated EVERY time (Write-Audit runs from the first refusal on, before the repository is known) and the canonical path is what gets
# written, so a hostile -AuditLog/-Ledger/-Repo combination can never make this script create or append to a file at a caller-chosen place.
# Returns '' when no acceptable target exists (the record is then skipped).
function Get-AuditTarget {
    $path = $AuditLog
    if (-not $path) {
        $path = ''
        if ($Ledger) {
            $lc = Test-DataPath 'Ledger' $Ledger 'ledger.md'
            if (-not $lc.Err) { $path = Join-Path (Split-Path -Parent $lc.Path) 'close-task.log' }
        }
        elseif ($sessionsDir) { $path = Join-Path $sessionsDir 'close-task.log' }
        if (-not $path -and $sessionsDir) { $path = Join-Path $sessionsDir 'close-task.log' }
    }
    if (-not $path) { return '' }
    $ac = Test-DataPath 'AuditLog' $path 'close-task.log'
    if ($ac.Err) { return '' }
    return $ac.Path
}

function Write-Audit([int]$code, [string]$text) {
    try {
        $path = Get-AuditTarget
        if (-not $path) { throw 'no acceptable audit path' }
        $safeId = if ($Id -cmatch '\A[A-Za-z0-9._-]{1,40}\z') { $Id } else { '?' }
        # shell control characters become '_': even a log that ends up in a startup/autorun place holds no chainable command
        $msg = [regex]::Replace((Clean-Text $text 200), '[&;|<>^%`]', '_')
        $line = "{0} {1} {2} {3}" -f (Get-Date -Format 'yyyy-MM-ddTHH:mm:ssK'), $safeId, $code, $msg
        [IO.File]::AppendAllText($path, $line + "`r`n", $utf8)
    }
    catch { Write-Output 'WARN audit record not written' }
}

function Exit-Close([int]$code) {
    # GATE3 review fix round 2: EVERY exit after the merge releases the bot-busy state `gate` (a push problem, exit 11/1, used to leave it there for ever)
    if ($script:gateHeld) { $script:gateHeld = $false; Move-Stato 'unita' -merge $mergeHash }
    if ($script:lockPath) {
        try { if (Test-Path -LiteralPath $script:lockPath) { Remove-Item -LiteralPath $script:lockPath -Force } } catch { }
        $script:lockPath = ''
    }
    exit $code
}

function Stop-Close([int]$code, [string]$reason) {
    $r = Clean-Text $reason 200
    # GATE3: the task sits in the bot-busy state `gate` from the merge until the close ends; any STOP after the merge releases it to `unita`
    if ($script:gateHeld) { $script:gateHeld = $false; Move-Stato 'unita' -merge $mergeHash }
    Write-Output "STOP $code $r"
    Write-Audit $code $r
    Exit-Close $code
}

function Invoke-Native([string]$exe, [string[]]$cmdArgs) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        if ($exe -like '*.ps1') { $out = @(& powershell -NoProfile -File $exe @cmdArgs 2>&1 | ForEach-Object { "$_" }) }
        else { $out = @(& $exe @cmdArgs 2>&1 | ForEach-Object { "$_" }) }
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previous }
    return [pscustomobject]@{ Code = $code; Out = $out }
}

function Invoke-Git([string[]]$gitArgs, [string]$dir = '') {
    if (-not $dir) { $dir = $script:mainRepo }
    return (Invoke-Native 'git' (@('-C', $dir) + $gitArgs))
}

# SCAN2-fix: git with the RAW stdout bytes. `& git ... | ForEach-Object` (Invoke-Native) also splits lines on a lone CR, which git and
# gitleaks do not: a scan guard built on it could see an inline allow marker on a fragment without its '+'. Here stdout is read whole
# (UTF-8) and split ONLY on LF / CRLF. Truncated = stdout cut at the 8 MB cap or not fully read; the guard refuses on it (a cut list is
# never "nothing found"). Self-test seam (RYZHUK_SELFTEST=1 only, can only LOWER the cap): RYZHUK_SCANGUARD_MAXOUT.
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
function Invoke-GitRaw([string[]]$gitArgs, [string]$dir, [int]$timeoutSec = 600) {
    $fail = { param([string]$why) [pscustomobject]@{ Code = -1; Out = @(); Err = @($why); Truncated = $true } }
    $gitCmd = Get-Command git -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $gitCmd) { return (& $fail 'git not found') }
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
    try { $p = [Diagnostics.Process]::Start($psi) } catch { return (& $fail "cannot start git: $($_.Exception.Message)") }
    try {
        $tOut = $p.StandardOutput.ReadToEndAsync()
        $tErr = $p.StandardError.ReadToEndAsync()
        try { $p.StandardInput.Close() } catch { }
        if (-not $p.WaitForExit($timeoutSec * 1000)) { try { $p.Kill() } catch { }; [void]$p.WaitForExit(5000); return (& $fail 'git timed out') }
        $o = ''
        $complete = $false
        try { if ($tOut.Wait(10000)) { $o = $tOut.Result; $complete = $true } } catch { }
        try { [void]$tErr.Wait(1000) } catch { }
        $cap = 8MB
        if ($env:RYZHUK_SELFTEST -ceq '1' -and $env:RYZHUK_SCANGUARD_MAXOUT -cmatch '\A[1-9][0-9]{0,15}\z') { $capN = [long]$env:RYZHUK_SCANGUARD_MAXOUT; if ($capN -lt $cap) { $cap = [int]$capN } }
        $over = ($o.Length -gt $cap)
        if ($over) { $o = $o.Substring(0, $cap) }
        $code = -1
        if (-not $over) { try { $code = $p.ExitCode } catch { $code = -1 } }
        return [pscustomobject]@{ Code = $code; Out = @($o -split "`r?`n" | Where-Object { $_ -ne '' }); Err = @(); Truncated = ($over -or -not $complete) }
    }
    finally { try { $p.Dispose() } catch { } }
}

function First-Line($r) { return ($r.Out | Where-Object { $_ } | Select-Object -First 1) }

function Get-Short([string]$rev) { return (First-Line (Invoke-Git @('rev-parse', '--short=7', $rev))) }

# ---------------------------------------------------------------- pipeline state file (STATO.json via stato.py), best effort
# Every call is best effort: a failure prints ONE `WARN stato: ...` line and never changes the verdict or the exit code.
# -DryRun never reaches a call (they all come after the merge); the guard below makes that explicit.
$script:statoOff = $false
function Invoke-StatoCli([string[]]$statoArgs) {
    return (Invoke-Native $python.Source (@('-I', $Stato) + $statoArgs))
}
function Move-Stato([string]$target, [string]$merge = '', [string]$gate = '', [string]$note = '') {
    if ($DryRun -or $script:statoOff) { return }
    if ($target -ceq 'unita' -or $target -ceq 'chiusa') { $script:gateHeld = $false }
    try {
        if (-not $Stato -or -not (Test-Path -LiteralPath $Stato -PathType Leaf)) {
            $script:statoOff = $true
            throw 'stato.py not found, state file not updated'
        }
        $steps = @('lanciata', 'implementata', 'in_review', 'gate', 'unita', 'chiusa')
        $ti = [Array]::IndexOf($steps, $target)
        if ($ti -lt 0) { throw "unknown target state $target" }
        $g = Invoke-StatoCli @('get', $Id)
        if ($g.Code -eq 3) {
            # unknown task: register it (state in_coda), then walk the legal steps
            $add = @('add', $Id, "--branch=$Branch")
            if ($wtPath) { $add += "--worktree=$wtPath" }
            $a = Invoke-StatoCli $add
            if ($a.Code -ne 0) { throw "add exit $($a.Code): $(Clean-Text ($a.Out | Select-Object -Last 1) 100)" }
            $ci = -1
        }
        elseif ($g.Code -ne 0) { throw "get exit $($g.Code): $(Clean-Text ($g.Out | Select-Object -Last 1) 100)" }
        else {
            $cur = ''
            try { $cur = [string](($g.Out -join "`n") | ConvertFrom-Json).stato } catch { $cur = '' }
            if ($cur -ceq 'in_coda') { $ci = -1 }
            else {
                $ci = [Array]::IndexOf($steps, $cur)
                if ($ci -lt 0) { throw "task is '$(Clean-Text $cur 20)', no legal path to $target" }
            }
        }
        # states already passed (or reached) are skipped: never a step backwards
        for ($i = $ci + 1; $i -le $ti; $i++) {
            $mv = @('move', $Id, $steps[$i])
            if ($i -eq $ti) {
                if ($merge) { $mv += "--merge=$merge" }
                if ($gate) { $mv += "--gate-log=$gate" }
                if ($note) { $mv += "--note=$note" }
            }
            $m = Invoke-StatoCli $mv
            if ($m.Code -ne 0) { throw "move $($steps[$i]) exit $($m.Code): $(Clean-Text ($m.Out | Select-Object -Last 1) 100)" }
        }
    }
    catch { Write-Output "WARN stato: $(Clean-Text $_.Exception.Message 160)" }
}

# ---------------------------------------------------------------- 1. arguments
if ($Id -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9._-]{0,39}\z' -or $Id.Contains('..')) {
    Stop-Close 2 'usage: -Id must match ^[A-Za-z0-9][A-Za-z0-9._-]{0,39}$ and not contain ..'
}
if ($Reviews.Count -eq 1 -and $Reviews[0] -eq '') { $Reviews = @() }
if (-not $Repo) { $Repo = Split-Path $PSScriptRoot -Parent }
$repoOk = $false
try { $repoOk = [bool](Test-Path -LiteralPath $Repo -PathType Container) } catch { $repoOk = $false }
if (-not $repoOk) { Stop-Close 2 "usage: -Repo not found: $Repo" }
if (-not (Get-Command git -CommandType Application -ErrorAction SilentlyContinue)) { Stop-Close 2 'usage: git not found' }
if ($SessionJsonl -and -not (Test-Path -LiteralPath $SessionJsonl -PathType Leaf)) { Stop-Close 2 'usage: -SessionJsonl is not a file' }
if ($Title.Length -gt 2000 -or $PrevCheck.Length -gt 2000) { Stop-Close 2 'usage: -Title/-PrevCheck longer than 2000 characters' }

# PERMASK1FIX4: repository-location variables would point every `git -C <dir>` below (and the -Repo pin) at one chosen repository: dropped.
foreach ($gv in 'GIT_DIR', 'GIT_COMMON_DIR', 'GIT_WORK_TREE', 'GIT_INDEX_FILE', 'GIT_OBJECT_DIRECTORY', 'GIT_ALTERNATE_OBJECT_DIRECTORIES', 'GIT_NAMESPACE') {
    Remove-Item -LiteralPath "Env:\$gv" -ErrorAction SilentlyContinue
}
$top = First-Line (Invoke-Git @('rev-parse', '--show-toplevel') $Repo)
$gitDirAbs = First-Line (Invoke-Git @('rev-parse', '--path-format=absolute', '--git-dir') $Repo)
$commonAbs = First-Line (Invoke-Git @('rev-parse', '--path-format=absolute', '--git-common-dir') $Repo)
if (-not $top -or -not $gitDirAbs -or -not $commonAbs) { Stop-Close 2 "usage: not a git repository: $Repo" }
# PERMASK1FIX4: the closer runs without a permission prompt (DEC-038) and executes <Repo>/scripts/verify.ps1 and status.ps1, so -Repo
# must be THIS repository: its absolute git common dir must equal the one of the repository holding this script. A script outside any
# repository, or a git error on either side, refuses (fail closed). No override, no environment seam.
function Get-CommonDirOf([string]$dir) {
    $g = Invoke-Git @('rev-parse', '--path-format=absolute', '--git-common-dir') $dir
    if ($g.Code -ne 0) { return '' }
    $l = First-Line $g
    if (-not $l) { return '' }
    try { return [IO.Path]::GetFullPath($l).TrimEnd('\', '/') } catch { return '' }
}
$selfCommon = Get-CommonDirOf $PSScriptRoot
$repoCommon = Get-CommonDirOf $Repo
$pathCmp = [StringComparison]::Ordinal
if ([Environment]::OSVersion.Platform -eq [PlatformID]::Win32NT) { $pathCmp = [StringComparison]::OrdinalIgnoreCase }
if (-not $selfCommon -or -not $repoCommon -or -not [string]::Equals($selfCommon, $repoCommon, $pathCmp)) {
    Stop-Close 2 "usage: -Repo is not this repository: $Repo (its git common dir differs from the one of $PSScriptRoot)"
}
$script:mainRepo = [IO.Path]::GetFullPath($top)
$script:commonDir = [IO.Path]::GetFullPath($commonAbs)
$script:excludeRoots = @($script:mainRepo, $script:commonDir)
if ([IO.Path]::GetFullPath($gitDirAbs).TrimEnd('\', '/') -ine $script:commonDir.TrimEnd('\', '/')) {
    Stop-Close 2 'usage: -Repo is a linked worktree, it must be the main checkout'
}
# -Stato / -StatoDir (caller-supplied): rooted, resolved HERE (before Set-Location into the merged tree), and never inside the repo,
# the git common dir or (checked again once known) the task worktree: a relative or in-repo -Stato would run branch code in the
# closer's context before the gate protection, an in-repo -StatoDir would dirty main after the merge.
# (Test-PathUnder / Test-HasReparseComponent / Test-DataPath live with the helpers at the top: Write-Audit needs them from the first line.)
function Resolve-StatoOption([string]$name, [string]$value) {
    # Only drive-letter absolute paths (X:\ or X:/): UNC (\\host\C$\...) and Win32 device prefixes (\\?\, \\.\, //?/, //./) are refused
    # because GetFullPath leaves them unchanged and the lexical containment check below would miss that they name the repo; 8.3 short
    # names (~1) are refused for the same reason (they alias a long path).
    if ($value.IndexOf([char]0) -ge 0 -or $value -cnotmatch '\A[A-Za-z]:[\\/]') {
        Stop-Close 2 "usage: -$name must be a rooted drive-letter path (X:\...), got a relative, drive-relative, UNC or device-prefixed value"
    }
    if ($value -match '~\d') { Stop-Close 2 "usage: -$name must not contain an 8.3 short-name segment (~<digit>)" }
    try { $full = [IO.Path]::GetFullPath($value) } catch { Stop-Close 2 "usage: -$name is not a valid path" }
    if (Test-HasReparseComponent $full) { Stop-Close 2 "usage: -$name must not pass through a junction, symlink or other reparse point" }
    foreach ($root in @($script:mainRepo, $script:commonDir)) {
        if (Test-PathUnder $full $root) { Stop-Close 2 "usage: -$name must be outside the repository and the git directory" }
    }
    return $full
}
if ($Stato) { $Stato = Resolve-StatoOption 'Stato' $Stato }
if ($StatoDir) { $StatoDir = Resolve-StatoOption 'StatoDir' $StatoDir; $env:RYZHUK_STATO_DIR = $StatoDir }

# HARDEN1: -Stato / -LedgerEntry / -TokenReport are PROGRAMS that get run. Accept only a path inside the trusted tools dir with the expected
# leaf, or (self-test seam) under $env:TEMP while RYZHUK_SELFTEST=1. Refused (exit 2) here, before the lock, the merge or anything else.
# The trusted dir is taken from the OS (known folder), never from %USERPROFILE%, which a caller can set.
function Resolve-ToolOption([string]$name, [string]$value, [string]$leaf, [bool]$given) {
    if (-not $value) { return $value }
    if ($value.IndexOf([char]0) -ge 0 -or $value -cnotmatch '\A[A-Za-z]:[\\/]') {
        Stop-Close 2 "usage: -$name must be a rooted drive-letter path to a trusted tool, got a relative, drive-relative, UNC or device-prefixed value"
    }
    if (@($value.Split([char[]]@('\', '/')) | Where-Object { $_ -ceq '..' }).Count -gt 0) { Stop-Close 2 "usage: -$name must not contain a .. segment" }
    if ($value -match '~\d') { Stop-Close 2 "usage: -$name must not contain an 8.3 short-name segment (~<digit>)" }
    try { $full = [IO.Path]::GetFullPath($value) } catch { Stop-Close 2 "usage: -$name is not a valid path" }
    # a default that does not exist runs nothing: left to the old missing-tool handling (exit 14 / WARN), as before HARDEN1
    if (-not $given -and -not (Test-Path -LiteralPath $full)) { return $full }
    if (Test-HasReparseComponent $full) { Stop-Close 2 "usage: -$name must not pass through a junction, symlink or other reparse point" }
    if (Test-Path -LiteralPath $full -PathType Container) { Stop-Close 2 "usage: -$name is a directory, not a file" }
    # a program inside the repository (or its git dir) could be code the branch adds: never, not even through the self-test seam
    foreach ($root in @($script:mainRepo, $script:commonDir)) {
        if (Test-PathUnder $full $root) { Stop-Close 2 "usage: -$name must be outside the repository and the git directory" }
    }
    if (Test-SelftestSeam $full) { return $full }
    $trusted = Get-TrustedToolsDir
    if (-not $trusted) { Stop-Close 2 "usage: -$name refused: the trusted tools dir cannot be determined" }
    if (-not (Test-PathUnder $full $trusted)) { Stop-Close 2 "usage: -$name must be inside the trusted tools dir ($trusted)" }
    if ((Split-Path -Leaf $full) -ine $leaf) { Stop-Close 2 "usage: -$name must be named $leaf" }
    return $full
}
$Stato = Resolve-ToolOption 'Stato' $Stato 'stato.py' $toolGiven.Stato
$LedgerEntry = Resolve-ToolOption 'LedgerEntry' $LedgerEntry 'ledger-entry.py' $toolGiven.LedgerEntry
$TokenReport = Resolve-ToolOption 'TokenReport' $TokenReport 'token_report.py' $toolGiven.TokenReport

# HARDEN1: -StatoDir / -Ledger / -AuditLog are WRITE targets (stato.py writes into the dir, ledger-entry.py appends to the ledger, the audit
# record is appended to the log): same containment as the tools plus a FIXED leaf, trusted sessions dir or (seam) %TEMP%. Refused (exit 2)
# before the lock, the merge or any other effect; from here on only the canonical paths returned by Test-DataPath are used.
if ($StatoDir) {
    $dc = Test-DataPath 'StatoDir' $StatoDir '' -AsDir
    if ($dc.Err) { Stop-Close 2 $dc.Err }
    $StatoDir = $dc.Path; $env:RYZHUK_STATO_DIR = $StatoDir
}
if (-not $Ledger) { $Ledger = if ($sessionsDir) { Join-Path $sessionsDir 'ledger.md' } else { '' } }
if ($Ledger) {
    $lc = Test-DataPath 'Ledger' $Ledger 'ledger.md'
    if ($lc.Err) { Stop-Close 2 $lc.Err }
    $Ledger = $lc.Path
}
if ($AuditLog) {
    $ac = Test-DataPath 'AuditLog' $AuditLog 'close-task.log'
    if ($ac.Err) { Stop-Close 2 $ac.Err }
    $AuditLog = $ac.Path
}
# Windows refuses to remove a directory that is some process's cwd (also this one's): work from the main checkout.
try { Set-Location -LiteralPath $script:mainRepo; [Environment]::CurrentDirectory = $script:mainRepo } catch { }

# branch: given (validated) or the single local task/<Id>-*
$branchPattern = '\Atask/[A-Za-z0-9][A-Za-z0-9._/-]{0,99}\z'
if ($Branch) {
    if ($Branch -cnotmatch $branchPattern -or $Branch.Contains('..') -or $Branch.Contains('//') -or $Branch.EndsWith('/') -or $Branch.EndsWith('.') -or $Branch.EndsWith('.lock') -or $Branch.Contains('/.')) {
        Stop-Close 2 'usage: -Branch must match ^task/[A-Za-z0-9][A-Za-z0-9._/-]{0,99}$ (no .., //, trailing / . .lock)'
    }
}
else {
    $refs = Invoke-Git @('for-each-ref', '--format=%(refname)', 'refs/heads/task/')
    if ($refs.Code -ne 0) { Stop-Close 2 'usage: cannot list branches' }
    $prefix = "refs/heads/task/$Id-"
    $found = @($refs.Out | Where-Object { $_ -and $_.StartsWith($prefix, [StringComparison]::Ordinal) } | ForEach-Object { $_.Substring('refs/heads/'.Length) })
    if ($found.Count -ne 1) { Stop-Close 2 "usage: expected exactly one local branch task/$Id-*, found $($found.Count)" }
    $Branch = $found[0]
    if ($Branch -cnotmatch $branchPattern -or $Branch.Contains('..') -or $Branch.EndsWith('.lock') -or $Branch.EndsWith('.')) { Stop-Close 2 'usage: the branch name is not acceptable' }
}
if ((Invoke-Git @('rev-parse', '--verify', '--quiet', "refs/heads/$Branch")).Code -ne 0) { Stop-Close 2 "usage: branch $Branch does not exist" }

# reviews: comma separated (an element that is an existing file is taken as is)
$reviewFiles = @()
foreach ($rv in $Reviews) {
    if (-not $rv) { continue }
    if (Test-Path -LiteralPath $rv -PathType Leaf) { $reviewFiles += $rv }
    else { $reviewFiles += @($rv -split ',' | Where-Object { $_.Trim() } | ForEach-Object { $_.Trim() }) }
}

# ledger tooling: -Ledger was defaulted and validated above (checked early: after the merge a missing tool would leave a half-closed task)

# lock: claimed before any check that can lead to a change (two concurrent closers)
$lockFile = Join-Path $script:commonDir 'ryzhuk-close-task.lock'
$claimed = $false
for ($attempt = 0; $attempt -lt 2 -and -not $claimed; $attempt++) {
    try {
        $fs = [IO.File]::Open($lockFile, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
        try { $bytes = [Text.Encoding]::ASCII.GetBytes([string]$PID); $fs.Write($bytes, 0, $bytes.Length) } finally { $fs.Dispose() }
        $script:lockPath = $lockFile
        $claimed = $true
    }
    catch [IO.IOException] {
        $holder = 0
        try { $holder = [int]([IO.File]::ReadAllText($lockFile).Trim()) } catch { $holder = 0 }
        $alive = $false
        if ($holder -gt 0) { try { $null = Get-Process -Id $holder -ErrorAction Stop; $alive = $true } catch { $alive = $false } }
        $fresh = $false
        try { $fresh = ((Get-Date) - (Get-Item -LiteralPath $lockFile).LastWriteTime).TotalSeconds -lt 30 } catch { $fresh = $true }
        if ($alive -or ($holder -le 0 -and $fresh)) { Stop-Close 10 "another close-task run (pid $holder) holds $lockFile" }
        # take over by RENAMING the stale file to a unique name (atomic), never delete-then-create: a racing closer's fresh lock
        # is then noticed (its content is not the stale holder we judged) instead of being deleted under it
        $aside = "$lockFile.stale-$PID-" + [Guid]::NewGuid().ToString('N')
        try { [IO.File]::Move($lockFile, $aside) } catch [IO.FileNotFoundException] { continue } catch { Stop-Close 10 "stale lock cannot be taken over: $lockFile" }
        $movedHolder = 0
        try { $movedHolder = [int]([IO.File]::ReadAllText($aside).Trim()) } catch { $movedHolder = 0 }
        if ($movedHolder -ne $holder) {
            try { [IO.File]::Move($aside, $lockFile) } catch { }
            Stop-Close 10 "another close-task run took the lock during the takeover: $lockFile"
        }
        try { Remove-Item -LiteralPath $aside -Force } catch { }
    }
    catch { Stop-Close 10 "cannot take the close lock: $($_.Exception.GetType().Name)" }
}
if (-not $claimed) { Stop-Close 10 'cannot take the close lock' }

# the gated-trees cache as it was BEFORE anything of this close ran: a GATE SKIP is only trusted for an entry listed here
# (an unreadable cache counts as empty: fail closed, no skip is accepted)
$gatedBefore = @{}
try {
    $gatedFile = Join-Path $script:commonDir 'ryzhuk-gated-trees'
    if (Test-Path -LiteralPath $gatedFile -PathType Leaf) {
        foreach ($gl in [IO.File]::ReadAllLines($gatedFile, $utf8)) { $gt = $gl.Trim(); if ($gt) { $gatedBefore[$gt] = $true } }
    }
}
catch { $gatedBefore = @{} }

# ---------------------------------------------------------------- 2. clean trees, main on main
$cur = First-Line (Invoke-Git @('symbolic-ref', '--short', '-q', 'HEAD'))
if ($cur -ne $mainName) { Stop-Close 10 "main checkout is on '$cur', not '$mainName'" }
$dirtyMain = @((Invoke-Git @('status', '--porcelain', '--untracked-files=all')).Out | Where-Object { $_ })
if ($dirtyMain.Count -gt 0) { Stop-Close 10 "main checkout is dirty ($($dirtyMain.Count) path(s), first: $($dirtyMain[0]))" }
$wtPath = ''
$cursor = ''
foreach ($l in (Invoke-Git @('worktree', 'list', '--porcelain')).Out) {
    if ($l -like 'worktree *') { $cursor = $l.Substring(9) }
    elseif ($l -ceq "branch refs/heads/$Branch") { $wtPath = $cursor }
}
if ($wtPath) {
    $sameAsMain = ([IO.Path]::GetFullPath($wtPath).TrimEnd('\', '/') -ieq $script:mainRepo.TrimEnd('\', '/'))
    if ($sameAsMain) { Stop-Close 2 "usage: $Branch is checked out in the main checkout" }
    if (-not (Test-Path -LiteralPath $wtPath -PathType Container)) { $wtPath = '' }
}
if ($wtPath) {
    $wtFull = [IO.Path]::GetFullPath($wtPath)
    $script:excludeRoots = @($script:mainRepo, $script:commonDir, $wtFull)
    foreach ($so in @(@('Stato', $Stato), @('StatoDir', $StatoDir), @('LedgerEntry', $LedgerEntry), @('TokenReport', $TokenReport), @('Ledger', $Ledger), @('AuditLog', $AuditLog))) {
        if ($so[1] -and (Test-PathUnder $so[1] $wtFull)) { Stop-Close 2 "usage: -$($so[0]) must be outside the task worktree" }
    }
}
if ($wtPath) {
    $st = Invoke-Git @('status', '--porcelain', '--untracked-files=all') $wtPath
    if ($st.Code -ne 0) { Stop-Close 10 "cannot read the status of the worktree $wtPath" }
    $dirtyWt = @($st.Out | Where-Object { $_ })
    if ($dirtyWt.Count -gt 0) { Stop-Close 10 "worktree is dirty ($($dirtyWt.Count) path(s), first: $($dirtyWt[0]))" }
}

# ---------------------------------------------------------------- 3-4. fast-mergeable base, commits ahead
$mainSha = First-Line (Invoke-Git @('rev-parse', "refs/heads/$mainName"))
$branchSha = First-Line (Invoke-Git @('rev-parse', "refs/heads/$Branch"))
if (-not $mainSha -or -not $branchSha) { Stop-Close 2 'usage: cannot resolve main or the branch' }
$anc = Invoke-Git @('merge-base', '--is-ancestor', $mainSha, $branchSha)
if ($anc.Code -eq 1) { Stop-Close 4 'not rebased: main moved (main is not an ancestor of the branch)' }
if ($anc.Code -ne 0) { Stop-Close 4 'cannot compare main with the branch' }
$commits = @((Invoke-Git @('rev-list', '--reverse', '--abbrev-commit', '--abbrev=7', "$mainSha..$branchSha")).Out | Where-Object { $_ })
if ($commits.Count -eq 0) { Stop-Close 4 "$Branch has no commits ahead of $mainName (already merged? run scripts/close-flow.ps1 $Id)" }
$commitList = ($commits | Select-Object -Last 12) -join ','

# gate-script paths are compared case-insensitively (NTFS): per-segment trailing dots/spaces dropped, lower-cased
function Get-PathKey([string]$p) {
    $segs = @($p.Replace('\', '/').Split('/') | ForEach-Object { $_.TrimEnd('.', ' ') })
    return ($segs -join '/').ToLowerInvariant()
}
# the merge of a branch based on main's tip has exactly the branch's tree: two of its paths that differ only in case
# (Scripts/Verify.ps1 beside scripts/verify.ps1) would be ONE file on a case-insensitive checkout, so such a tree is refused
$lt = Invoke-Git @('-c', 'core.quotepath=false', 'ls-tree', '-r', '--name-only', $branchSha)
if ($lt.Code -ne 0) { Stop-Close 4 'cannot list the branch tree' }
$seenKeys = @{}
foreach ($tp in $lt.Out) {
    if (-not $tp) { continue }
    $k = Get-PathKey $tp
    if ($seenKeys.ContainsKey($k)) { Stop-Close 4 "branch tree has paths that collide case-insensitively: $(Clean-Text $seenKeys[$k] 80) / $(Clean-Text $tp 80) (nothing merged)" }
    $seenKeys[$k] = $tp
}

# -Push preflight: a diverged origin/main must be found BEFORE the merge
if ($Push) {
    if ((Invoke-Git @('remote', 'get-url', $remote)).Code -ne 0) { Stop-Close 2 "usage: -Push needs a remote named $remote" }
    $fe = Invoke-Git @('fetch', '--quiet', $remote, "+refs/heads/${mainName}:refs/remotes/$remote/$mainName")
    if ($fe.Code -ne 0) { Stop-Close 2 "usage: cannot fetch $remote/$mainName for -Push" }
    $oc = Invoke-Git @('merge-base', '--is-ancestor', "refs/remotes/$remote/$mainName", $mainSha)
    if ($oc.Code -ne 0) { Stop-Close 4 "$remote/$mainName is not an ancestor of local $mainName (diverged): nothing merged" }
    # resolved HERE, in the source repo: inside the scan clone refs/remotes/origin/main is the source's local main (empty range)
    $originSha = First-Line (Invoke-Git @('rev-parse', '--verify', "refs/remotes/$remote/$mainName"))
    if (-not $originSha) { Stop-Close 2 "usage: cannot resolve $remote/$mainName for -Push" }
}

# ---------------------------------------------------------------- 5. independent review (DEC-005)
if ($reviewFiles.Count -eq 0) { Stop-Close 12 'no review: -Reviews needs at least one review file (independent review is mandatory); produce the review with scripts/review-pack.ps1 -Id <ID>, run revisore-codice on it, pass its report as -Reviews' }
foreach ($rf in $reviewFiles) {
    if (-not (Test-Path -LiteralPath $rf -PathType Leaf)) { Stop-Close 12 "review file missing: $(Split-Path -Leaf $rf)" }
    $head = New-Object byte[] 65536
    try { $fsr = [IO.File]::OpenRead($rf); try { $n = $fsr.Read($head, 0, $head.Length) } finally { $fsr.Dispose() } }
    catch { Stop-Close 12 "review file unreadable: $(Split-Path -Leaf $rf)" }
    $txt = [Text.Encoding]::UTF8.GetString($head, 0, $n).Replace([string][char]0xFEFF, '').Replace([string][char]0, ' ')
    if ($txt.Trim().Length -eq 0) { Stop-Close 12 "review file empty: $(Split-Path -Leaf $rf)" }
}
# ledger tooling (see above); exit 14 while nothing has changed yet
if (-not $Ledger -or -not (Test-Path -LiteralPath $Ledger -PathType Leaf)) { Stop-Close 14 'ledger tooling: the ledger file is missing (nothing changed)' }
if (-not $LedgerEntry -or -not (Test-Path -LiteralPath $LedgerEntry -PathType Leaf)) { Stop-Close 14 'ledger tooling: ledger-entry.py is missing (nothing changed)' }
$python = Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $python) { Stop-Close 14 'ledger tooling: python is not on PATH (nothing changed)' }

# ---------------------------------------------------------------- 6. gitleaks over main..branch (config from main's tree, BEFORE the merge)
$gitleaks = Get-Command gitleaks -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $gitleaks) { Stop-Close 11 'gitleaks is not on PATH (fail closed, nothing changed)' }
# SCAN2: before gitleaks the range is checked for scan suppression coming from the scanned commits themselves (inline allow marker,
# .gitleaks* files); the helper is main's own script (this running copy), never the branch's. No override flag.
$scanGuard = Join-Path $PSScriptRoot 'scan-range-guard.ps1'
if (-not (Test-Path -LiteralPath $scanGuard -PathType Leaf)) { Stop-Close 11 'scripts/scan-range-guard.ps1 is missing (fail closed, nothing changed)' }
. $scanGuard
# SYNC3: -Push publishes through main's own helper (this running copy's directory), never the branch's; checked before the merge
$publishHelper = Join-Path $PSScriptRoot 'publish-main-pr.ps1'
if ($Push -and -not (Test-Path -LiteralPath $publishHelper -PathType Leaf)) { Stop-Close 11 'scripts/publish-main-pr.ps1 is missing (fail closed, nothing changed)' }
$scanRunner = { param([string]$dir, [string[]]$a) Invoke-GitRaw $a $dir }

function Test-Leaks([string]$base, [string]$tip, [string]$configRef, [string]$label) {
    $dir = Join-Path ([IO.Path]::GetTempPath()) ('ryzhuk-ct-gl-' + [Guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
        $clone = Join-Path $dir 'scan'
        $cfg = Join-Path $dir 'gitleaks.toml'
        $text = "[extend]`nuseDefault = true`n"
        if ((Invoke-Git @('cat-file', '-e', "${configRef}:.gitleaks.toml")).Code -eq 0) {
            $show = Invoke-Git @('show', "${configRef}:.gitleaks.toml")
            if ($show.Code -ne 0) { return "cannot read the pre-merge .gitleaks.toml ($label)" }
            $text = ($show.Out -join "`n") + "`n"
        }
        [IO.File]::WriteAllText($cfg, $text, $utf8)
        $cl = Invoke-Git @('clone', '--quiet', '--no-checkout', '--', $script:mainRepo, $clone)
        if ($cl.Code -ne 0) { return "cannot create the scan clone ($label)" }
        $guard = [string](Test-ScanRange -GitRunner $scanRunner -Dir $clone -Base $base -Tip $tip)
        if ($guard) { return $guard }
        $g = Invoke-Native $gitleaks.Source @('detect', '--source', $clone, "--log-opts=$base..$tip", '--config', $cfg, '--no-banner', '--redact', '--ignore-gitleaks-allow')
        if ($g.Code -ne 0) {
            $hint = @($g.Out | Where-Object { $_ -match '^(RuleID|File|Line|Commit):' } | Select-Object -First 3) -join '; '
            return "gitleaks exit $($g.Code) in $label $hint"
        }
        return ''
    }
    finally { if (Test-Path -LiteralPath $dir) { try { Remove-Item -LiteralPath $dir -Recurse -Force -ErrorAction SilentlyContinue } catch { } } }
}
$leak = Test-Leaks $mainSha $branchSha $mainSha "$mainName..$Branch"
if ($leak) { Stop-Close 11 $leak }

# status.ps1 -Check: a stale block would be rewritten on main after the merge and block the next close. The script is main's
# (pre-merge commit), run from a temp dir against an export (git archive) of the files it reads at the branch tip: no code
# of the branch ever runs in this process's context before the gate (it could forge ryzhuk-gated-trees)
$mainStatus = Invoke-Git @('show', "${mainSha}:scripts/status.ps1")
if ($mainStatus.Code -eq 0) {
    $stDir = Join-Path ([IO.Path]::GetTempPath()) ('ryzhuk-ct-st-' + [Guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType Directory -Path (Join-Path $stDir 'scripts') -Force | Out-Null
        $stFile = Join-Path $stDir 'scripts/status.ps1'
        [IO.File]::WriteAllText($stFile, (($mainStatus.Out -join "`n") + "`n"), (New-Object Text.UTF8Encoding($true)))
        # only the files the script reads, and only those the branch has (a missing one makes the real script fail: fail closed)
        $exportPaths = @('docs/ROADMAP.json', 'docs/PROJECT_STATUS.md', 'NEXT.md' | Where-Object { (Invoke-Git @('cat-file', '-e', "${branchSha}:$_")).Code -eq 0 })
        if ($exportPaths.Count -gt 0) {
            $zip = Join-Path $stDir 'branch.zip'
            $ar = Invoke-Git (@('archive', '--format=zip', "--output=$zip", $branchSha, '--') + $exportPaths)
            if ($ar.Code -ne 0) { Stop-Close 10 "status check: cannot export the branch files: $(Clean-Text ($ar.Out | Select-Object -Last 1) 100)" }
            Add-Type -AssemblyName System.IO.Compression.FileSystem
            $rootFull = [IO.Path]::GetFullPath($stDir).TrimEnd([char]92, '/') + [IO.Path]::DirectorySeparatorChar
            $za = [IO.Compression.ZipFile]::OpenRead($zip)
            try {
                foreach ($ze in $za.Entries) {
                    if (-not $ze.Name) { continue }
                    $dest = [IO.Path]::GetFullPath((Join-Path $stDir $ze.FullName))
                    if (-not $dest.StartsWith($rootFull, [StringComparison]::OrdinalIgnoreCase)) { Stop-Close 10 'status check: the export holds a path outside its directory' }
                    New-Item -ItemType Directory -Path (Split-Path -Parent $dest) -Force | Out-Null
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($ze, $dest, $true)
                }
            }
            finally { $za.Dispose() }
        }
        $sc = Invoke-Native $stFile @('-Check')
    }
    finally { if (Test-Path -LiteralPath $stDir) { try { Remove-Item -LiteralPath $stDir -Recurse -Force -ErrorAction SilentlyContinue } catch { } } }
    if ($sc.Code -ne 0 -and ($sc.Out -join "`n") -match 'STATUS STALE') { Stop-Close 10 'status stale: run scripts/status.ps1 and commit on the branch' }
    if ($sc.Code -ne 0) { Stop-Close 10 "status check failed (exit $($sc.Code)): $(Clean-Text ($sc.Out | Select-Object -Last 1) 100)" }
}

$titleClean = Clean-Text $Title 100
if (-not $titleClean) { $titleClean = Clean-Text (First-Line (Invoke-Git @('log', '-1', '--format=%s', $branchSha))) 100 }
if (-not $titleClean) { $titleClean = $Id }
Write-Output "OK $($commits.Count) commit(s) ahead, trees clean, $($reviewFiles.Count) review(s), gitleaks clean ($mainName..$Branch)"

# GATE3 retired (process v2 stage 8): scripts/gate-tier.ps1 is gone; the legacy close always runs the full gate.
# Risk routing now lives in the reviewer router (pick-reviewer.ps1) and the batch areas of `rz batch` (PROCESSO.md sec. 5).
function Get-GateTier([string]$base, [string]$head) {
    $reason = if ($FullGate) { '-FullGate' } else { 'full gate (gate-tier.ps1 retired, process v2)' }
    return [pscustomobject]@{ Tier = 'full'; Reason = $reason; DocsOnly = $false; Slow = @() }
}

# ---------------------------------------------------------------- 7. dry run stops here
if ($DryRun) {
    $dryTier = Get-GateTier $mainSha $branchSha
    Write-Output "WOULD gate tier $($dryTier.Tier) ($($dryTier.Reason))"
    Write-Output "WOULD git merge --no-ff $Branch into $mainName"
    Write-Output 'WOULD scripts/verify.ps1 -SkipIfGated on main, then scripts/gate-summary.ps1 on its log'
    Write-Output "WOULD git worktree remove $(if ($wtPath) { $wtPath } else { '(none)' }); git branch -d $Branch; scripts/status.ps1"
    Write-Output $(if ($Push) { "WOULD gitleaks $remote/$mainName..HEAD, publish-main-pr.ps1 (PR via publish/main-<sha12>), leased delete of $remote/$Branch" } else { 'not pushed (no -Push)' })
    Write-Output "WOULD ledger-entry.py --id $Id (+ token report$(if ($SessionJsonl) { '' } else { ' --task' }))"
    Write-Output "tools: ledger-entry=$LedgerEntry token_report=$TokenReport stato=$Stato"
    Write-Output "data: ledger=$Ledger audit=$(Get-AuditTarget)"
    Write-Audit 0 "dry-run ok $Branch"
    Exit-Close 0
}

# ---------------------------------------------------------------- 8. merge
$headBefore = First-Line (Invoke-Git @('rev-parse', 'HEAD'))
# merge the SHA that was scanned, never the name (a tag task/X-a would shadow the branch); re-verify nothing moved since the checks
if ($headBefore -ne $mainSha -or (First-Line (Invoke-Git @('rev-parse', "refs/heads/$Branch"))) -ne $branchSha) {
    Stop-Close 4 'main or the branch moved since the checks: nothing merged'
}
$m = Invoke-Git @('merge', '--no-ff', '--no-edit', '-m', "Merge ${Branch}: $Id $titleClean", $branchSha)
if ($m.Code -ne 0) {
    if ((Invoke-Git @('rev-parse', '-q', '--verify', 'MERGE_HEAD')).Code -eq 0) { $null = Invoke-Git @('merge', '--abort') }
    $headNow = First-Line (Invoke-Git @('rev-parse', 'HEAD'))
    if ($headNow -ne $headBefore) { $null = Invoke-Git @('reset', '--keep', $headBefore) }
    Stop-Close 4 "merge failed and was aborted, main unchanged at $(Get-Short $headBefore)"
}
$mergeFull = First-Line (Invoke-Git @('rev-parse', 'HEAD'))
$mergeParents = @((First-Line (Invoke-Git @('rev-list', '--parents', '-n', '1', 'HEAD'))) -split ' ')
if ($mergeParents.Count -ne 3 -or $mergeParents[1] -ne $headBefore -or $mergeParents[2] -ne $branchSha) {
    $null = Invoke-Git @('reset', '--keep', $headBefore)
    Stop-Close 4 "the merge parents are not main and the scanned branch tip: reset to $(Get-Short $headBefore)"
}
$mergeHash = Get-Short 'HEAD'
Write-Output "MERGED $mergeHash ($Branch)"
Write-Audit 0 "merged $Branch at $mergeHash"
# GATE3: `gate` is a bot-busy state (gate_idle / guardiano_ram): the low path's build/fast stages hold no machine lock, so this is what keeps the
# idle gate bot away until the close ends. Stop-Close moves the task on to `unita` on any red/STOP; a green close walks on to `chiusa`.
Move-Stato 'gate' -merge $mergeHash
$script:gateHeld = $true

# ---------------------------------------------------------------- 9. gate on main
# gate-summary comes from the PRE-merge main (copied to TEMP), not from the merged tree
function Invoke-GateSummaryOf([string]$logPath) {
    $gsDir = Join-Path ([IO.Path]::GetTempPath()) ('ryzhuk-ct-gs-' + [Guid]::NewGuid().ToString('N'))
    $gsShow = Invoke-Git @('show', "${headBefore}:scripts/gate-summary.ps1")
    if ($gsShow.Code -ne 0) { return [pscustomobject]@{ Code = 2; Out = @() } }
    try {
        New-Item -ItemType Directory -Path $gsDir -Force | Out-Null
        $gsFile = Join-Path $gsDir 'gate-summary.ps1'
        [IO.File]::WriteAllText($gsFile, (($gsShow.Out -join "`n") + "`n"), (New-Object Text.UTF8Encoding($true)))
        return (Invoke-Native $gsFile @('-Log', $logPath))
    }
    finally { try { Remove-Item -LiteralPath $gsDir -Recurse -Force -ErrorAction SilentlyContinue } catch { } }
}
$verify = Join-Path $script:mainRepo 'scripts/verify.ps1'
$gateLog = ''
$red = ''
# the merge must leave main's working tree clean (a case-folding or hook leftover would change what the gate runs): never auto-undone
$dirtyMerge = @((Invoke-Git @('status', '--porcelain', '--untracked-files=all')).Out | Where-Object { $_ })
if ($dirtyMerge.Count -gt 0) {
    Write-Output "main keeps the merge at $mergeHash; to undo: git revert -m 1 $mergeHash"
    Stop-Close 4 "main is dirty right after the merge ($($dirtyMerge.Count) path(s), first: $(Clean-Text $dirtyMerge[0] 80)): gate not run, nothing deleted"
}
# the gate scripts must not come from the code being gated: if the merge changes any file the gate loads, the gate is run by hand.
# The list is the fixed core plus every scripts/*.ps1 that main's (pre-merge) verify.ps1 names; compared case-insensitively
$gateNames = @{}
foreach ($gn in 'verify.ps1', 'status.ps1', 'gate-summary.ps1', 'gate-ledger.ps1', 'lint-tests.ps1', 'select-tests.ps1', 'coverage-gate.ps1', 'pick-reviewer.ps1') { $gateNames[$gn] = $true }
$vSrc = Invoke-Git @('show', "${mainSha}:scripts/verify.ps1")
$sList = Invoke-Git @('-c', 'core.quotepath=false', 'ls-tree', '--name-only', $mainSha, 'scripts/')
if ($vSrc.Code -eq 0 -and $sList.Code -eq 0) {
    $vText = ($vSrc.Out -join "`n").ToLowerInvariant()
    foreach ($sn in $sList.Out) {
        $leaf = ($sn -replace '^scripts/', '').ToLowerInvariant()
        if ($leaf -like '*.ps1' -and $vText.Contains($leaf)) { $gateNames[$leaf] = $true }
    }
}
$gateKeys = @($gateNames.Keys | ForEach-Object { "scripts/$_" })
$nm = Invoke-Git @('-c', 'core.quotepath=false', 'diff', '--name-only', '--no-renames', $headBefore, $mergeFull)
if ($nm.Code -ne 0 -or @($nm.Out | Where-Object { $_ -and ($gateKeys -contains (Get-PathKey $_)) }).Count -gt 0) {
    Write-Output "main keeps the merge at $mergeHash; to undo: git revert -m 1 $mergeHash"
    # GATE3: the branch-authored gate scripts must never be run unattended by the idle gate bot: mark the merged tree "manual gate required"
    # (line `<tree> <unix seconds>`; the bot drops it when that tree shows up in ryzhuk-gated-trees, after 7 days, or when the tree left main's
    # history). If the marker cannot be written the task
    # stays in `gate` (bot-busy) instead of moving to `unita`.
    try {
        $mTree = First-Line (Invoke-Git @('rev-parse', "${mergeFull}^{tree}"))
        if ($mTree -cnotmatch '\A[0-9a-f]{40,64}\z') { throw 'no tree id' }
        [IO.File]::AppendAllText((Join-Path $script:commonDir 'ryzhuk-manual-gate'), "$mTree $([DateTimeOffset]::UtcNow.ToUnixTimeSeconds())`n", (New-Object Text.UTF8Encoding($false)))
    }
    catch { Write-Output 'WARN manual-gate marker not written: task stays in state gate'; $script:gateHeld = $false }
    Stop-Close 13 'gate scripts changed, gate by hand'
}
# GATE3: risk tier of the merged diff (retired: always full)
$tierInfo = Get-GateTier $headBefore $mergeFull
Write-Output "gate tier $($tierInfo.Tier): $($tierInfo.Reason)"
$lowTier = ($tierInfo.Tier -ceq 'low' -and -not $tierInfo.DocsOnly)
if (-not (Test-Path -LiteralPath $verify -PathType Leaf)) { $red = 'scripts/verify.ps1 is missing on main' }
elseif ($lowTier) {
    # low risk: build + fast tier + the Slow classes of the touched test files; every test stage is judged by gate-summary.ps1.
    # The tree is NOT recorded in ryzhuk-gated-trees (verify.ps1 records only a full gate), so a later full gate or the idle gate bot still covers it.
    $vb = Invoke-Native $verify @('-Stage', 'build')
    if ($vb.Code -ne 0) { $red = "tier low: verify.ps1 -Stage build exit $($vb.Code)" }
    $lowStages = @(, @('fast', @('-Stage', 'fast', '-NoRestore')))
    if ($tierInfo.Slow.Count -gt 0) {
        $lowFilter = (@($tierInfo.Slow | ForEach-Object { "FullyQualifiedName~$_" })) -join '|'
        $lowStages += , @('slow-touched', @('-Stage', 'test', '-NoRestore', '-Filter', $lowFilter))
    }
    foreach ($ls in $lowStages) {
        if ($red) { break }
        $lv = Invoke-Native $verify $ls[1]
        $lLine = $lv.Out | Where-Object { $_ -match '^Full log:\s*\S' } | Select-Object -Last 1
        $lLog = if ($lLine) { ([regex]::Match($lLine, '^Full log:\s*(.+?)\s*$')).Groups[1].Value } else { '' }
        if ($lv.Code -ne 0) { $red = "tier low: verify.ps1 $($ls[0]) exit $($lv.Code)" }
        elseif (-not $lLog -or -not (Test-Path -LiteralPath $lLog -PathType Leaf)) { $red = "tier low: verify.ps1 $($ls[0]) produced no log" }
        else {
            $gateLog = $lLog
            $gs = Invoke-GateSummaryOf $lLog
            $tests = $gs.Out | Where-Object { $_ -like 'tests:*' } | Select-Object -First 1
            Write-Output $(if ($tests) { "gate $($ls[0]) $tests" } else { "gate $($ls[0]): gate-summary exit $($gs.Code)" })
            if ($gs.Code -ne 0) { $red = "tier low: $($ls[0]) gate-summary exit $($gs.Code) (no Passed! line or failures)" }
        }
    }
    if (-not $red) { Write-Output 'GATE TIER low: build+fast+slow-touched PASS' }
}
else {
    $v = Invoke-Native $verify @('-SkipIfGated')
    $logLine = $v.Out | Where-Object { $_ -match '^Full log:\s*\S' } | Select-Object -Last 1
    $skipLine = $v.Out | Where-Object { $_ -match '^\s*GATE SKIP:' } | Select-Object -Last 1
    if ($skipLine) { Write-Output ('gate not run, reason: ' + (Clean-Text $skipLine 160)) }   # FLOW1: say why the gate was skipped
    if ($v.Code -eq 0 -and $skipLine) {
        # a GATE SKIP is only trusted for a tree that was listed in ryzhuk-gated-trees BEFORE this close started
        $mergedTree = First-Line (Invoke-Git @('rev-parse', "${mergeFull}^{tree}"))
        $sm = [regex]::Match($skipLine, '^\s*GATE SKIP: tree (\S+) already gated\s*$')
        $sd = [regex]::Match($skipLine, '^\s*GATE SKIP: only docs changed since gated tree (\S+) \(')
        if ($sm.Success) { $skipTree = $sm.Groups[1].Value; $skipOk = ($skipTree -ceq $mergedTree -and $gatedBefore.ContainsKey($skipTree)) }
        elseif ($sd.Success) { $skipOk = $gatedBefore.ContainsKey($sd.Groups[1].Value) }
        else { $skipOk = $false }
        if (-not $skipOk) { $red = 'GATE SKIP is not backed by a gated-trees entry that predates this close' }
    }
    if ($red) { }   # the skip was refused above
    elseif ($logLine) { $gateLog = ([regex]::Match($logLine, '^Full log:\s*(.+?)\s*$')).Groups[1].Value }
    elseif ($v.Code -eq 0 -and $skipLine) {
        # verify skips the gate (tree already gated) without a log: keep its words as the evidence file
        $gateLog = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-close-gate-{0}-{1:yyyyMMdd-HHmmss}.log" -f $Id, (Get-Date))
        try { [IO.File]::WriteAllText($gateLog, (($v.Out | Select-Object -Last 20) -join "`n") + "`n", $utf8) } catch { $gateLog = '' }
    }
    if ($red) { }
    elseif ($v.Code -ne 0) { $red = "verify.ps1 exit $($v.Code)" }
    elseif (-not $gateLog -or -not (Test-Path -LiteralPath $gateLog -PathType Leaf)) { $red = 'verify.ps1 produced no log' }
    else {
        $gs = Invoke-GateSummaryOf $gateLog
        $tests = $gs.Out | Where-Object { $_ -like 'tests:*' } | Select-Object -First 1
        Write-Output $(if ($tests) { "gate $tests" } else { "gate-summary exit $($gs.Code)" })
        if ($gs.Code -ne 0) { $red = "gate-summary exit $($gs.Code) (no Passed! line or failures)" }
    }
}
if ($red) {
    Write-Output "RED GATE: main at $mergeHash merged but NOT clean, fix or git revert -m 1 $mergeHash"
    Stop-Close 13 "red gate after the merge: $red"
}

# ---------------------------------------------------------------- 10. cleanup
# PROC-AUTO1-C: worktree entries (path, branch, lock). A lock is stale only when its reason names a pid (`pid <1-10 digits>`) that is NOT running;
# a live pid (an owner session), a reason without a pid, an overflowing or zero pid and any doubt count as "not stale": the worktree is left alone.
function Get-WorktreeList {
    $res = @()
    $cur = $null
    foreach ($l in (Invoke-Git @('worktree', 'list', '--porcelain')).Out) {
        if ($l -like 'worktree *') { if ($cur) { $res += $cur }; $cur = @{ Path = $l.Substring(9); Branch = ''; Locked = $false; Reason = '' } }
        elseif (-not $cur) { continue }
        elseif ($l -clike 'branch refs/heads/*') { $cur.Branch = $l.Substring(18) }
        elseif ($l -ceq 'locked') { $cur.Locked = $true }
        elseif ($l -clike 'locked *') { $cur.Locked = $true; $cur.Reason = $l.Substring(7) }
    }
    if ($cur) { $res += $cur }
    return $res
}
function Test-LockStale($entry) {
    if (-not $entry.Locked) { return $false }
    $m = [regex]::Match([string]$entry.Reason, '(?i)\bpid\s+([0-9]{1,10})\b')
    if (-not $m.Success) { return $false }
    $n = 0L
    if (-not [long]::TryParse($m.Groups[1].Value, [ref]$n) -or $n -le 0 -or $n -gt [int]::MaxValue) { return $false }
    try { $null = [Diagnostics.Process]::GetProcessById([int]$n); return $false }
    catch [ArgumentException] { return $true }
    catch { return $false }
}
# unlock + plain remove (never --force: a dirty worktree is refused); if the remove fails the lock is put back
function Remove-StaleWorktree($entry) {
    $u = Invoke-Git @('worktree', 'unlock', $entry.Path)
    if ($u.Code -ne 0) { return $u }
    $rm = Invoke-Git @('worktree', 'remove', $entry.Path)
    if ($rm.Code -ne 0) { $null = Invoke-Git @('worktree', 'lock', '--reason', [string]$entry.Reason, $entry.Path) }
    return $rm
}
function Test-SamePath([string]$a, [string]$b) {
    try { return ([IO.Path]::GetFullPath($a).TrimEnd('\', '/') -ieq [IO.Path]::GetFullPath($b).TrimEnd('\', '/')) } catch { return $false }
}
if ($wtPath) {
    $own = @(Get-WorktreeList | Where-Object { Test-SamePath $_.Path $wtPath }) | Select-Object -First 1
    $rm = Invoke-Git @('worktree', 'remove', $wtPath)
    if ($rm.Code -ne 0 -and $own -and (Test-LockStale $own)) {
        $rm = Remove-StaleWorktree $own
        if ($rm.Code -eq 0) { Write-Output 'OK stale lock released (its pid is not running), worktree removed'; Write-Audit 0 "worktree of $Branch had a stale lock: released and removed" }
    }
    if ($rm.Code -ne 0) { Stop-Close 1 "merged and gated, but git worktree remove failed (run from outside it, remove by hand): $($rm.Out | Select-Object -Last 1)" }
    if ((Test-Path -LiteralPath $wtPath -PathType Container) -and -not (Get-ChildItem -LiteralPath $wtPath -Force | Select-Object -First 1)) {
        try { [IO.Directory]::Delete($wtPath, $false) } catch { }
    }
}
$bd = Invoke-Git @('branch', '-d', $Branch)
if ($bd.Code -ne 0) {
    # PROC-AUTO1-C: `git branch -d` also refuses a branch main contains when its upstream (origin/<branch>) is behind the tip. If the branch is
    # an ancestor of main and checked out nowhere, nothing is lost: delete it, leased on the verified tip (update-ref <ref> <old>), never a bare -D.
    $bdMsg = [string](@($bd.Out | Where-Object { $_ -match '^(error|fatal)' }) + @($bd.Out | Where-Object { $_ }) | Select-Object -First 1)
    $tipNow = First-Line (Invoke-Git @('rev-parse', '--verify', '--quiet', "refs/heads/$Branch"))
    $isAnc = $tipNow -and ((Invoke-Git @('merge-base', '--is-ancestor', $tipNow, "refs/heads/$mainName")).Code -eq 0)
    $checkedOut = @(Get-WorktreeList | Where-Object { $_.Branch -ceq $Branch }).Count -gt 0
    if (-not $isAnc -or $checkedOut) { Stop-Close 1 "merged and gated, but git branch -d failed: $bdMsg" }
    $del = Invoke-Git @('update-ref', '-d', "refs/heads/$Branch", $tipNow)
    if ($del.Code -ne 0) { Stop-Close 1 "merged and gated, but the branch could not be deleted at the verified tip: $($del.Out | Select-Object -Last 1)" }
    $null = Invoke-Git @('config', '--remove-section', "branch.$Branch")   # exit 128 when it has no config: nothing to do
    Write-Output 'OK branch cleaned (ancestor of main)'
    Write-Audit 0 "branch $Branch cleaned: ancestor of main at $(Get-Short $tipNow), git branch -d refused ($(Clean-Text $bdMsg 60))"
}
# PROC-AUTO1-C: other LOCKED worktrees of merged task branches whose lock names a dead pid are removed (best effort, never changes the verdict);
# unlocked worktrees, live-pid locks, dirty trees and unmerged branches are never touched
try {
    foreach ($ent in @(Get-WorktreeList)) {
        if (-not $ent.Locked -or $ent.Branch -cnotlike 'task/*' -or $ent.Branch -ceq $Branch -or (Test-SamePath $ent.Path $script:mainRepo)) { continue }
        if (-not (Test-LockStale $ent) -or -not (Test-Path -LiteralPath $ent.Path -PathType Container)) { continue }
        $eTip = First-Line (Invoke-Git @('rev-parse', '--verify', '--quiet', "refs/heads/$($ent.Branch)"))
        if (-not $eTip -or (Invoke-Git @('merge-base', '--is-ancestor', $eTip, "refs/heads/$mainName")).Code -ne 0) { continue }
        $es = Invoke-Git @('status', '--porcelain', '--untracked-files=all') $ent.Path
        if ($es.Code -ne 0 -or @($es.Out | Where-Object { $_ }).Count -gt 0) { continue }
        $er = Remove-StaleWorktree $ent
        if ($er.Code -eq 0) { Write-Output "OK stale worktree removed ($(Clean-Text $ent.Branch 60), locked by a pid that is not running)"; Write-Audit 0 "stale locked worktree of $($ent.Branch) removed" }
        else { Write-Output "WARN stale worktree kept ($(Clean-Text $ent.Branch 60)): $(Clean-Text ($er.Out | Select-Object -Last 1) 80)" }
    }
}
catch { Write-Output "WARN stale-worktree sweep failed ($(Clean-Text $_.Exception.Message 80))" }
$statusScript = Join-Path $script:mainRepo 'scripts/status.ps1'
$statusNote = 'status.ps1 not found'
if (Test-Path -LiteralPath $statusScript -PathType Leaf) {
    $sr = Invoke-Native $statusScript @()
    $statusNote = if ($sr.Code -eq 0) { 'status.ps1 ran' } else { "WARN status.ps1 exit $($sr.Code)" }
}
$dirtyAfter = @((Invoke-Git @('status', '--porcelain', '--untracked-files=all')).Out | Where-Object { $_ })
if ($dirtyAfter.Count -gt 0) {
    Write-Output "WARN main is dirty after status.ps1 ($($dirtyAfter.Count) path(s), first: $(Clean-Text $dirtyAfter[0] 80)): commit or restore it, the next close is blocked until then"
}
Write-Output "CLEANED worktree $(if ($wtPath) { 'removed' } else { '(none)' }), branch $Branch deleted, $statusNote"

# ---------------------------------------------------------------- 11. push (fast-forward only), leased remote-branch delete
$finalCode = 0
if (-not $Push) { Write-Output 'not pushed (no -Push)' }
else {
    $pushLeak = Test-Leaks $originSha $mergeFull $mainSha "$remote/$mainName..HEAD"
    if ($pushLeak) {
        Write-Output "STOP 11 push skipped: $(Clean-Text $pushLeak 150)"
        Write-Audit 11 "push skipped: $pushLeak"
        $finalCode = 11
    }
    else {
        # SYNC3: origin/main is protected, so the scanned merge commit goes out as a PR (never `git push origin main`)
        $pu = Invoke-Native $publishHelper @('-Repo', $script:mainRepo, '-Sha', $mergeFull)
        if ($pu.Code -ne 0) {
            Write-Output "STOP 1 publish failed (main not published, nothing forced): $(Clean-Text ($pu.Out | Select-Object -Last 1) 160)"
            Write-Audit 1 'publish failed'
            $finalCode = 1
        }
        else {
            Write-Output "PUBLISHED pr $mergeHash via $(Clean-Text ($pu.Out | Where-Object { $_ -match '^(PR|NOTE) ' } | Select-Object -Last 1) 200)"
            $ls = Invoke-Git @('ls-remote', '--heads', $remote, "refs/heads/$Branch")
            $remoteTip = ''
            if ($ls.Code -eq 0) { $remoteTip = ([string](First-Line $ls) -split '\s+' | Select-Object -First 1) }
            if ($remoteTip) {
                # the lease is the tip we verified: the merged branch tip, or an OLDER remote tip that main contains (origin/<branch> behind the local branch)
                $leaseSha = $branchSha
                if ($remoteTip -cne $branchSha -and (Invoke-Git @('merge-base', '--is-ancestor', $remoteTip, $mergeFull)).Code -eq 0) { $leaseSha = $remoteTip }
                $del = Invoke-Git @('push', "--force-with-lease=refs/heads/${Branch}:$leaseSha", $remote, ":refs/heads/$Branch")
                if ($del.Code -eq 0) { Write-Output "DELETED $remote/$Branch" }
                else { Write-Output "WARN remote branch kept: $remote/$Branch is not at the merged tip $(Get-Short $branchSha) (lease)" }
            }
        }
    }
}

# ---------------------------------------------------------------- 12. token report (best effort)
$tokensFile = ''
# PROC6: always measured; without -SessionJsonl token_report.py finds the task's transcript itself (--task), so the ledger never says "not recorded"
if (-not $DryRun) {
    try {
        $py = $python.Source
        if (-not (Test-Path -LiteralPath $TokenReport -PathType Leaf)) { throw 'token_report.py not found' }
        $trArgs = if ($SessionJsonl) { @('-I', $TokenReport, $SessionJsonl, '--log', $Id) } else { @('-I', $TokenReport, '--task', $Id, '--log', $Id) }
        $tr = Invoke-Native $py $trArgs
        if ($tr.Code -ne 0) { throw "token_report exit $($tr.Code)" }
        $tokensFile = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-close-tokens-{0}.txt" -f [Guid]::NewGuid().ToString('N'))
        [IO.File]::WriteAllText($tokensFile, (($tr.Out | Select-Object -First 3) -join "`n") + "`n", $utf8)
        Write-Output "tokens: $(Clean-Text ($tr.Out | Select-Object -First 1) 120)"
    }
    catch {
        $tokensFile = ''
        Write-Output "WARN token report failed ($(Clean-Text $_.Exception.Message 80)); tokens not recorded"
    }
}

# ---------------------------------------------------------------- 13. ledger
# --name=value everywhere: a value that starts with '-' can never be taken for an option by argparse
$le = @($LedgerEntry, '--id', $Id, "--title=$titleClean", '--merge', $mergeHash, "--commits=$commitList", "--gate-log=$gateLog", "--ledger=$Ledger", "--repo=$($script:mainRepo)")
if ($Chain) { $le += "--chain=$Chain" }
foreach ($rf in $reviewFiles) { $le += "--review=$rf" }
if ($tokensFile) { $le += "--tokens=$tokensFile" }
if ($PrevCheck) { $le += "--prevcheck=$(Clean-Text $PrevCheck 300)" }
$lr = Invoke-Native $python.Source (@('-I') + $le)
if ($tokensFile) { try { Remove-Item -LiteralPath $tokensFile -Force } catch { } }
if ($lr.Code -ne 0) {
    Write-Output "NOTE: merged $mergeHash and gated, but the ledger entry was not written; write it by hand"
    Move-Stato 'chiusa' -merge $mergeHash -gate $gateLog -note 'ledger-da-riparare'
    Stop-Close 14 "ledger-entry.py exit $($lr.Code): $(Clean-Text ($lr.Out | Select-Object -First 1) 150)"
}
Write-Output (Clean-Text ($lr.Out | Select-Object -First 1) 150)

if ($finalCode -ne 0) {
    Write-Audit $finalCode "closed $Id with a push problem"
    Exit-Close $finalCode
}
Move-Stato 'chiusa' -merge $mergeHash -gate $gateLog
Write-Output "CLOSED $Id merge $mergeHash gate $gateLog"
Write-Audit 0 "closed $Id merge $mergeHash"
Exit-Close 0
