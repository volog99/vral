#Requires -PSEdition Desktop
<#
.SYNOPSIS
  Shared by scripts/close-task.ps1 and scripts/sync-git.ps1 (dot-sourced, runs nothing by itself): refuses a commit range in which the
  scanned commits themselves could suppress the gitleaks scan (task SCAN2). Fail closed.

.DESCRIPTION
  The scripts read the gitleaks config from the already published base, so a branch cannot bring its own config. A commit INSIDE the
  scanned range can still hide a secret in two ways that this guard checks BEFORE gitleaks runs:
    1. an ADDED line (any commit of the range, any case) carries gitleaks' inline allow marker: gitleaks honours it in the content;
    2. the range changes (adds, edits, renames, deletes) a path whose leaf starts with `.gitleaks` (.gitleaks.toml, .gitleaksignore,
       .gitleaksbaseline, ...), at any directory depth, any case: once published, a later scan would trust it.
  There is NO override flag: a change to those files is made by the owner outside the scripted path (a dedicated reviewed task, merged and
  pushed by hand), never by the closer. Unreadable output, a failed git call, a diff over 4 MB, a path list over 4 MB of characters or
  a runner result that was cut short (Truncated -eq $true, or no Truncated property at all) is a refusal as well: truncated output is never
  evidence that nothing was there.

  Test-ScanRange -GitRunner <scriptblock (dir, args) -> object with Code, Out(lines) and Truncated(bool); lines are split ONLY on LF/CRLF,
    never on a lone CR (git and gitleaks do not split there: a runner built on PowerShell's `& git` pipeline would)> -Dir <repo to inspect> -Base <full sha> -Tip <full sha>
    returns '' when the range is clean, else ONE line naming the file(s); it never contains the content of a line.
  The caller passes the same throwaway --no-checkout clone that gitleaks scans, so git sees the exact same objects and attributes.

  Binary files (as git decides, the same view gitleaks gets from `git log -p`) are ignored; every commit of the range is inspected, merges
  against each parent, so a marker added in one commit and removed in the next is still found. The file with the marker text in this
  header is deliberately written without the marker (this script must itself be pushable through the guard).
#>

# the marker as a case-insensitive character-class pattern: the literal never appears in this file
$script:ScanGuardMarkerPattern = '[gG][iI][tT][lL][eE][aA][kK][sS]:[aA][lL][lL][oO][wW]'
$script:ScanGuardMaxChars = 4MB
$script:ScanGuardMaxPathChars = 4MB
$script:ScanGuardMaxPaths = 100000

# Self-test seam (same idea as close-task's RYZHUK_SELFTEST): only with RYZHUK_SELFTEST exactly '1' the named variable may LOWER a cap
# (a positive integer below the default); anything else (unset, garbage, zero, negative, above the default) keeps the default.
# It can never switch a limit off or raise it, so a hostile environment can only make the guard stricter.
function Get-ScanGuardCap([string]$name, [long]$default) {
    if ($env:RYZHUK_SELFTEST -cne '1') { return $default }
    $v = [Environment]::GetEnvironmentVariable($name)
    if ($v -and $v -cmatch '\A[1-9][0-9]{0,15}\z') { $n = [long]$v; if ($n -lt $default) { return $n } }
    return $default
}

# true unless the runner explicitly reported a complete (not cut short) result: a missing property is a refusal too (fail closed)
function Test-ScanGuardCut($r) {
    if ($null -eq $r) { return $true }
    $p = $r.PSObject.Properties['Truncated']
    return ($null -eq $p -or $p.Value -ne $false)
}
$script:ScanGuardShow = 5

function ConvertTo-ScanGuardName([string]$s, [int]$max = 80) {
    if ($null -eq $s -or $s.Length -eq 0) { return '?' }
    $t = [regex]::Replace($s, '[\x00-\x1f\x7f\u0085  ﻿]', '?')
    if ($t.Length -gt $max) { $t = $t.Substring(0, $max) + '...' }
    return $t
}

function Test-ScanRange {
    param(
        [Parameter(Mandatory = $true)][scriptblock]$GitRunner,
        [Parameter(Mandatory = $true)][string]$Dir,
        [Parameter(Mandatory = $true)][string]$Base,
        [Parameter(Mandatory = $true)][string]$Tip
    )
    $shaRx = '\A[0-9a-f]{40,64}\z'
    if ($Base -cnotmatch $shaRx -or $Tip -cnotmatch $shaRx) { return 'scan-range guard: base or tip is not a full commit id (fail closed, nothing changed)' }
    $range = "$Base..$Tip"
    $show = $script:ScanGuardShow
    $maxChars = Get-ScanGuardCap 'RYZHUK_SCANGUARD_MAXDIFFCHARS' $script:ScanGuardMaxChars
    $maxPathChars = Get-ScanGuardCap 'RYZHUK_SCANGUARD_MAXPATHCHARS' $script:ScanGuardMaxPathChars

    # ---- 1. scanner config / baseline paths changed anywhere in the range
    $names = & $GitRunner $Dir @('-c', 'core.quotepath=off', 'log', '-m', '--no-renames', '--name-only', '--no-color', '--format=', $range, '--')
    if ($null -eq $names) { return 'scan-range guard: cannot list the paths changed in the range (fail closed, nothing changed)' }
    if (Test-ScanGuardCut $names) { return 'scan-range guard: the path list of the range was truncated or incomplete, cannot inspect it (fail closed, nothing changed)' }
    if ($names.Code -ne 0) { return 'scan-range guard: cannot list the paths changed in the range (fail closed, nothing changed)' }
    $paths = @($names.Out)
    $pathChars = 0
    foreach ($pl in $paths) { $pathChars += $pl.Length + 1 }
    if ($pathChars -ge $maxPathChars) { return "scan-range guard: the path list of the range is longer than $maxPathChars characters, cannot inspect it (fail closed, nothing changed)" }
    if ($paths.Count -gt $script:ScanGuardMaxPaths) { return "scan-range guard: the range changes more than $($script:ScanGuardMaxPaths) paths, cannot inspect it (fail closed, nothing changed)" }
    $cfg = New-Object 'System.Collections.Generic.List[string]'
    $seen = @{}
    foreach ($line in $paths) {
        if (-not $line) { continue }
        $hit = $false
        if ($line.StartsWith('"')) {
            # git quotes a path with control characters, quotes or backslashes: judge it conservatively, by the substring
            $hit = ($line -match '(?i)\.gitleaks')
        }
        else {
            $leaf = $line.Substring($line.LastIndexOfAny([char[]]@('/', '\')) + 1)
            $hit = ($leaf -match '(?i)\A(\.gitleaks|gitlea~\d)')
        }
        if ($hit -and -not $seen.ContainsKey($line)) { $seen[$line] = $true; [void]$cfg.Add($line) }
    }
    if ($cfg.Count -gt 0) {
        $list = (@($cfg | Select-Object -First $show | ForEach-Object { ConvertTo-ScanGuardName $_ }) -join ', ')
        $more = if ($cfg.Count -gt $show) { " (+$($cfg.Count - $show) more)" } else { '' }
        return "scan-range guard: the range changes gitleaks config/baseline file(s): $list$more; the owner changes these outside the closer (nothing changed)"
    }

    # ---- 2. the inline allow marker on an added line (git pickaxe keeps only the files whose changes involve it)
    $diff = & $GitRunner $Dir @('-c', 'core.quotepath=off', 'log', '-m', '--no-renames', '-p', '-U0', '--no-color', '--no-ext-diff', '--no-textconv', '--format=%H', "-G$($script:ScanGuardMarkerPattern)", $range, '--')
    if ($null -eq $diff) { return 'scan-range guard: cannot read the diff of the range (fail closed, nothing changed)' }
    if (Test-ScanGuardCut $diff) { return 'scan-range guard: the diff of the files touching the allow marker is larger than 4 MB (or its output was truncated), cannot inspect it (fail closed, nothing changed)' }
    if ($diff.Code -ne 0) { return 'scan-range guard: cannot read the diff of the range (fail closed, nothing changed)' }
    $total = 0
    foreach ($l in $diff.Out) { $total += $l.Length + 1 }
    if ($total -ge $maxChars) { return 'scan-range guard: the diff of the files touching the allow marker is larger than 4 MB (or its output was truncated), cannot inspect it (fail closed, nothing changed)' }
    $rx = New-Object Text.RegularExpressions.Regex($script:ScanGuardMarkerPattern)
    $cur = '?'; $commit = ''
    $files = New-Object 'System.Collections.Generic.List[string]'
    $firstCommit = ''
    $fseen = @{}
    foreach ($l in $diff.Out) {
        if ($l.Length -eq 0) { continue }
        if ($l.StartsWith('diff --git ')) {
            $rest = $l.Substring(11)
            $cur = ConvertTo-ScanGuardName $rest
            # no renames: "a/<p> b/<p>", so the path is exactly (len - 5) / 2 characters after "a/"
            if ($rest.StartsWith('a/') -and $rest.Length -ge 5 -and (($rest.Length - 5) % 2) -eq 0) { $cur = ConvertTo-ScanGuardName $rest.Substring(2, [int](($rest.Length - 5) / 2)) }
            continue
        }
        if ($l -cmatch $shaRx) { $commit = $l.Substring(0, 7); continue }
        # every '+' line is a candidate (a '+++ ' header only matters when the NAME holds the marker): a superset, never a miss
        if ($l[0] -eq '+' -and $rx.IsMatch($l)) {
            if (-not $fseen.ContainsKey($cur)) { $fseen[$cur] = $true; [void]$files.Add($cur) }
            if (-not $firstCommit) { $firstCommit = $commit }
        }
    }
    if ($files.Count -gt 0) {
        $list = (@($files | Select-Object -First $show) -join ', ')
        $more = if ($files.Count -gt $show) { " (+$($files.Count - $show) more)" } else { '' }
        return "scan-range guard: an inline gitleaks allow marker is added in $list$more (commit $firstCommit); remove it (nothing changed)"
    }
    return ''
}
