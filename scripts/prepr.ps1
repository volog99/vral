<#
.SYNOPSIS
  Pre-PR leftover check (METODO1, docs/process/PROCESSO.md sec. 16): scans only the lines ADDED since the merge base with
  -Base (committed and uncommitted) in code files for debug leftovers. No AI, read-only.
.DESCRIPTION
  File names come from `git diff -M --name-status -z` (a moved file is diffed against its old path) and `git ls-files --others --exclude-standard -z` (NUL-separated, so spaces,
  quotes and non-ASCII names are exact); each file is diffed alone with a literal pathspec and its added lines are counted
  from the hunk headers, so a content line that looks like a `+++` header is still scanned. New untracked code files count as
  wholly added; symlinks and other non-regular entries are skipped, and files over 2 MB are skipped (not hand-written code).
  Rules (one finding per matching added line):
    todo       TODO / FIXME / XXX as a word
    console    console.log(
    debugger   JS `debugger;` or .NET Debugger.Break( / Debugger.Launch(
    only       describe.only( / it.only( / test.only(
  Code files: .cs .js .mjs .cjs .ts .ps1 .psm1 .py .kt .kts .sh .html .css (Markdown and data files are not scanned).
  A line that really needs one of these words carries the marker `prepr:allow` (the reviewer checks why).
  Diff cap (PROCESSO.md sec. 3, the single place that writes the number): the cap is read from `<Base>:docs/process/PROCESSO.md`
  (the base, never the branch, so a branch cannot raise its own cap) by the regex `Tetto di diff: (\d+) righe`; a missing or
  unreadable cap is exit 2 `PREPR USAGE: diff cap not found`. n = lines added + removed since the merge base (`git diff --numstat`,
  working tree, binaries count 0) + lines of untracked non-ignored regular files up to 2 MB, excluding `docs/process/riuso/`.
  `DIFF <n>/<cap>` is always printed before the verdict. Over the cap: a line `Deroga: <reason>` in the `-Brief` file or in the
  last commit above the merge base (`<mergebase>..HEAD`, so a Deroga that sits in the base never counts; case-sensitive) prints `DIFF DEROGA <reason>` and the run continues; otherwise `DIFF OVER CAP` is printed and counts as one finding.
  -Base must be the branch the task was created from (the LOCAL `task/<BATCH>` for a batch task, `origin/main` otherwise): the cap marker
  is read from it, and an earlier integrated task would otherwise count in n. Attributes are read from the merge base, not the branch.
  A binary entry whose file has no NUL byte prints `DIFF BINARY <path>` and counts as one finding each (fail closed).
  Output: `LEFTOVER <rule> <path>:<line>` per finding (at most 50), then `PREPR OK` (exit 0) or `PREPR FAIL <n>` (exit 1).
  exit 2: usage or unreadable input (no git repo, unknown -Base, no merge base, cap not found, unreadable -Brief, git or file read failure).
.EXAMPLE
  powershell -NoProfile -File scripts/prepr.ps1
  powershell -NoProfile -File scripts/prepr.ps1 -Repo .claude/worktrees/<task> -Base main
  powershell -NoProfile -File scripts/prepr.ps1 -Base origin/main -Brief path/to/brief.md
#>
param(
    [string]$Repo = (Split-Path $PSScriptRoot -Parent),
    [string]$Base = 'origin/main',
    [string]$Brief = ''
)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$maxBytes = 2MB

function Stop-Usage([string]$why) { Write-Output "PREPR USAGE: $why"; exit 2 }

function Invoke-RepoGit([string[]]$a) {
    # git prints paths as UTF-8 (core.quotepath=off); decode them as UTF-8 on every host.
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'; $enc = [Console]::OutputEncoding
    try { [Console]::OutputEncoding = $utf8; $o = @(& git -C $Repo -c core.quotepath=off @a 2>$null | ForEach-Object { "$_" }); $code = $LASTEXITCODE }
    finally { [Console]::OutputEncoding = $enc; $ErrorActionPreference = $p }
    return [pscustomobject]@{ Code = $code; Lines = $o }
}
function Get-ZList([string[]]$a, [string]$what) {
    $r = Invoke-RepoGit $a
    if ($r.Code -ne 0) { Stop-Usage "git $what failed in '$Repo'" }
    # PowerShell splits native output on CR and LF, so such a name comes back with a LF in it: refuse it, never skip it.
    $items = @(($r.Lines -join "`n").Split([char]0) | Where-Object { $_ -ne '' })
    foreach ($i in $items) { if ($i -match '[\x00-\x08\x0A-\x1F]') { Stop-Usage "unsupported control character in a file name from git $what" } }
    return $items
}

$mb = Invoke-RepoGit @('merge-base', $Base, 'HEAD')
if ($mb.Code -ne 0 -or $mb.Lines.Count -lt 1) { Stop-Usage "no merge base between '$Base' and HEAD in '$Repo'" }
$baseSha = $mb.Lines[0].Trim()

$briefText = ''
if ($Brief -ne '') {
    try {
        $bi = New-Object System.IO.FileInfo($Brief)
        if (-not $bi.Exists -or $bi.Length -gt 1MB) { Stop-Usage "cannot read -Brief '$Brief'" }
        $briefText = [IO.File]::ReadAllText($bi.FullName, $utf8)
    }
    catch { Stop-Usage "cannot read -Brief '$Brief'" }
}
# Diff cap: from the base ref (never the branch), single source PROCESSO.md sec. 3.
if ($Base.StartsWith('-')) { Stop-Usage "invalid -Base '$Base'" }
$capShow = Invoke-RepoGit @('show', ($Base + ':docs/process/PROCESSO.md'))
$cap = 0
if ($capShow.Code -eq 0 -and (($capShow.Lines -join "`n") -match 'Tetto di diff: (\d+) righe')) { $cap = [int]$Matches[1] }
if ($cap -le 0) { Stop-Usage 'diff cap not found' }
$riusoPrefix = 'docs/process/riuso/'
$diffLines = 0
# Attributes come from the base commit (git >= 2.40 --attr-source), never from the branch: a branch `.gitattributes` with `-diff`
# or `binary` would turn every numstat entry into `- -` and zero the count. Without the option the run is refused (fail closed).
$attrOpt = '--attr-source=' + $baseSha
$probe = Invoke-RepoGit @($attrOpt, 'rev-parse', '--git-dir')
if ($probe.Code -ne 0) { Stop-Usage 'git too old for --attr-source (needs 2.40)' }
$numstat = @(Get-ZList @($attrOpt, 'diff', '-M', '--numstat', '-z', $baseSha) 'diff --numstat')
$binaries = New-Object System.Collections.Generic.List[string]
$k = 0
while ($k -lt $numstat.Count) {
    if ($numstat[$k] -notmatch '^(\d+|-)\t(\d+|-)\t(.*)$') { Stop-Usage 'unexpected git diff --numstat output' }
    $add = 0; $del = 0
    if ($Matches[1] -ne '-') { $add = [int]$Matches[1] }
    if ($Matches[2] -ne '-') { $del = [int]$Matches[2] }
    $isBinary = ($Matches[1] -eq '-' -and $Matches[2] -eq '-')
    $path = $Matches[3]
    if ($path -eq '') {
        if ($k + 2 -ge $numstat.Count) { Stop-Usage 'truncated git diff --numstat output' }
        $path = $numstat[$k + 2]; $k += 3
    }
    else { $k++ }
    if (-not $path.StartsWith($riusoPrefix)) {
        $diffLines += $add + $del
        if ($isBinary) { $binaries.Add($path) }
    }
}
# -M: a moved file keeps its old lines as old (only lines added in the move are new). Tokens: status, path [, new path].
$status = Get-ZList @('diff', '-M', '--name-status', '-z', $baseSha) 'diff --name-status'
$changed = New-Object System.Collections.Generic.List[object]
$k = 0
while ($k -lt $status.Count) {
    $st = $status[$k]
    if ($st -match '^[RC]\d*$') {
        if ($k + 2 -ge $status.Count) { Stop-Usage 'truncated git diff --name-status output' }
        $changed.Add([pscustomobject]@{ Old = $status[$k + 1]; New = $status[$k + 2] }); $k += 3
    }
    elseif ($st -match '^[ADMTUX]$') {
        if ($k + 1 -ge $status.Count) { Stop-Usage 'truncated git diff --name-status output' }
        $changed.Add([pscustomobject]@{ Old = $null; New = $status[$k + 1] }); $k += 2
    }
    else { Stop-Usage "unexpected git diff --name-status token '$st'" }
}
$untracked = Get-ZList @('ls-files', '--others', '--exclude-standard', '-z') 'ls-files'

$codeExt = @('.cs', '.js', '.mjs', '.cjs', '.ts', '.ps1', '.psm1', '.py', '.kt', '.kts', '.sh', '.html', '.css')
# This script and its self-test name the patterns on purpose.
$selfPaths = @('scripts/prepr.ps1', 'scripts/tests/prepr-selftest.ps1')
$rules = @(
    @{ Name = 'todo'; Rx = '\b(TODO|FIXME|XXX)\b' },
    @{ Name = 'console'; Rx = '\bconsole\.log\(' },
    @{ Name = 'debugger'; Rx = '(^|[^\w.])debugger\s*;|\bDebugger\.(Break|Launch)\(' },
    @{ Name = 'only'; Rx = '\b(describe|it|test)\.only\(' }
)

$findings = New-Object System.Collections.Generic.List[string]
function Test-Scanned([string]$rel) {
    # Extension by string ops: [IO.Path]::GetExtension throws on quotes or tabs in Windows PowerShell 5.1.
    $dot = $rel.LastIndexOf('.'); $slash = $rel.LastIndexOf('/')
    if ($dot -le $slash) { return $false }
    $ext = $rel.Substring($dot).ToLowerInvariant()
    return ($codeExt -contains $ext) -and -not ($selfPaths -contains $rel)
}
function Test-AddedLine([string]$rel, [int]$n, [string]$text) {
    if ($text -match 'prepr:allow') { return }
    foreach ($r in $rules) {
        if ($text -cmatch $r.Rx) { $findings.Add(("LEFTOVER {0} {1}:{2}" -f $r.Name, $rel, $n)) }
    }
}

# Tracked changes: one diff per file; inside a hunk the header counts say how many lines belong to it.
foreach ($c in $changed) {
    $rel = $c.New
    if (-not (Test-Scanned $rel)) { continue }
    $spec = @('--', (':(literal)' + $rel))
    if ($c.Old) { $spec += (':(literal)' + $c.Old) }
    $d = Invoke-RepoGit (@($attrOpt, 'diff', '-M', '--unified=0', '--no-color', '--no-ext-diff', $baseSha) + $spec)
    if ($d.Code -ne 0) { Stop-Usage "git diff failed for '$rel'" }
    $oldLeft = 0; $newLeft = 0; $line = 0
    foreach ($l in $d.Lines) {
        if ($oldLeft -le 0 -and $newLeft -le 0) {
            if ($l -match '^@@ -\d+(,(\d+))? \+(\d+)(,(\d+))? @@') {
                $oldLeft = 1; if ($Matches[2]) { $oldLeft = [int]$Matches[2] }
                $newLeft = 1; if ($Matches[5]) { $newLeft = [int]$Matches[5] }
                $line = [int]$Matches[3]
            }
            continue
        }
        if ($l.StartsWith('+')) { Test-AddedLine $rel $line $l.Substring(1); $line++; $newLeft-- }
        elseif ($l.StartsWith('-')) { $oldLeft-- }
    }
}

# New files not yet added to git: every line counts as added; only regular files, read with a bounded stream.
foreach ($rel in $untracked) {
    $scan = Test-Scanned $rel
    $count = -not $rel.StartsWith($riusoPrefix)
    if (-not $scan -and -not $count) { continue }
    $full = Join-Path $Repo $rel
    $total = 0; $buf = $null
    try {
        $fi = New-Object System.IO.FileInfo($full)
        if (-not $fi.Exists -or ($fi.Attributes -band [IO.FileAttributes]::ReparsePoint)) { continue }
        if ($fi.Length -gt $maxBytes) { continue }
        $fs = [IO.File]::Open($full, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        try {
            $buf = New-Object byte[] ($maxBytes + 1)
            while ($total -lt $buf.Length) {
                $n = $fs.Read($buf, $total, $buf.Length - $total)
                if ($n -le 0) { break }
                $total += $n
            }
        }
        finally { $fs.Dispose() }
    }
    catch { Stop-Usage "cannot read '$rel'" }
    if ($total -gt $maxBytes) { continue }
    if ($count -and [Array]::IndexOf($buf, [byte]0, 0, $total) -lt 0) {
        $txt = $utf8.GetString($buf, 0, $total)
        $diffLines += $txt.Split([char]10).Count - 1
        if ($txt.Length -gt 0 -and -not $txt.EndsWith("`n")) { $diffLines++ }
    }
    if (-not $scan) { continue }
    $n = 0
    foreach ($t in ($utf8.GetString($buf, 0, $total) -split "\r?\n")) { $n++; Test-AddedLine $rel $n $t }
}

Write-Output ("DIFF {0}/{1}" -f $diffLines, $cap)
$extra = 0
# A binary numstat entry counts 0 lines; accept it only when git's own test agrees (a NUL in the first 8000 bytes of the new file).
foreach ($bp in $binaries) {
    $full = Join-Path $Repo $bp
    $fi = New-Object System.IO.FileInfo($full)
    if (-not $fi.Exists) { continue }
    $hasNul = $false
    try {
        $fs = [IO.File]::Open($full, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
        try {
            $head = New-Object byte[] 8000
            $got = $fs.Read($head, 0, $head.Length)
            if ($got -gt 0) { $hasNul = [Array]::IndexOf($head, [byte]0, 0, $got) -ge 0 }
        }
        finally { $fs.Dispose() }
    }
    catch { Stop-Usage "cannot read '$bp'" }
    if (-not $hasNul) { Write-Output ("DIFF BINARY {0}" -f $bp); $extra++ }
}
if ($diffLines -gt $cap) {
    $reason = ''
    $sources = New-Object System.Collections.Generic.List[string]
    if ($briefText -ne '') { $sources.Add($briefText) }
    $lm = Invoke-RepoGit @('log', '-1', '--format=%B', ($baseSha + '..HEAD'))
    if ($lm.Code -eq 0) { $sources.Add(($lm.Lines -join "`n")) }
    foreach ($src in $sources) {
        foreach ($l in ($src -split "\r?\n")) {
            if ($reason -eq '' -and $l -cmatch '^Deroga:\s*(\S.*)$') { $reason = $Matches[1].Trim() }
        }
    }
    if ($reason -ne '') { Write-Output ("DIFF DEROGA {0}" -f $reason) }
    else { Write-Output 'DIFF OVER CAP'; $extra = 1 }
}

$findings | Select-Object -First 50 | ForEach-Object { Write-Output $_ }
if ($findings.Count -gt 50) { Write-Output ("... {0} more" -f ($findings.Count - 50)) }
$total = $findings.Count + $extra
if ($total -eq 0) { Write-Output 'PREPR OK'; exit 0 }
Write-Output ("PREPR FAIL {0}" -f $total); exit 1
