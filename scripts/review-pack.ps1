<#
.SYNOPSIS
  Builds ONE file with the minimum context an independent reviewer needs (AUTO1-C, no AI): the brief's Acceptance and
  Out of scope text, the pick-reviewer recommendation, `git diff --stat` and the diff of a task branch against main.
.DESCRIPTION
  Writes <Out>/review-<Id>.md and prints ONE line: `<path> <bytes> bytes`.
  The diff is cut at -MaxKB (default 400) at a line boundary with `TRUNCATED: N more KB, read the files`.
  bin/, obj/, TestResults/, node_modules/, *.lock and binary files are left out of stat and diff (only their count is shown).
  The left side of the diff is the merge-base of main and the branch (identical to `main..<branch>` when the branch is based on
  main's tip, which close-task.ps1 enforces; it avoids showing later main commits as deletions).
  Secrets (bot tokens, ghp_/sk-/AKIA keys, `token|secret|password|api_key = value`, also as PREFIX_TOKEN= or a quoted JSON key) are redacted and control characters removed
  before anything is written. The recommendation comes from scripts/pick-reviewer.ps1 run against main's router; if it cannot
  answer (error, too many paths, odd path names) the pack says `revisore-sicurezza` (fail closed).
  Parameters: -Id (task id), -Branch (default: the single task/<Id> or task/<Id>-* branch), -Brief (path of the brief file),
  -Repo (default: the checkout holding this script), -Out (default ~/.claude/tools/sessions/briefs/<Id>), -MaxKB (1..10240),
  -RedProof (off by default: without it the pack is unchanged). With it scripts/red-proof.ps1 runs on the branch (-Base = the merge-base above,
  -Head = the branch tip, -Brief when given) and the pack ends with `## Red proof (scripts/red-proof.ps1, exit <n>)` and its output lines
  (at most 200, redacted). A red-proof exit 1 does not fail the pack; exit 2 or a missing script gives `not run: <reason>`.
  Exit codes: 0 ok, 2 usage / unreadable input / ambiguous branch / unwritable -Out, 4 git failure (not a repository, no main,
  branch not found, diff failed). Nothing is written on a non-zero exit.
.EXAMPLE
  powershell -NoProfile -File scripts/review-pack.ps1 -Id AUTO1 -Brief C:\jobs\AUTO1\sliceC.md
#>
[CmdletBinding()]
param(
    [string]$Id = '',
    [string]$Branch = '',
    [string]$Brief = '',
    [string]$Repo = '',
    [string]$Out = '',
    [int]$MaxKB = 400,
    [switch]$RedProof
)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$strictUtf8 = New-Object System.Text.UTF8Encoding($false, $true)
$maxBriefBytes = 1MB
$hardCap = 64MB          # never keep more than this much git output in memory
$sectionCap = 20000      # chars per brief section

function Fail([int]$code, [string]$msg) { [Console]::Error.WriteLine("review-pack: $msg"); exit $code }

# ---- arguments (nothing is created before every check passed)
if ($Id -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9._-]{0,39}\z' -or $Id.Contains('..')) { Fail 2 "bad -Id (ASCII letters, digits, . _ -; 1-40 chars; no '..')" }
if ($Branch) {
    if ($Branch -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9._/-]{0,99}\z' -or $Branch.Contains('..') -or $Branch.Contains('//') -or $Branch.EndsWith('/') -or $Branch.EndsWith('.') -or $Branch.EndsWith('.lock')) {
        Fail 2 "bad -Branch name: '$Branch'"
    }
}
if ($MaxKB -lt 1 -or $MaxKB -gt 10240) { Fail 2 '-MaxKB must be 1..10240' }
if (-not $Repo) { $Repo = Split-Path -Parent $PSScriptRoot }
if (-not (Test-Path -LiteralPath $Repo -PathType Container)) { Fail 2 "repo directory not found: $Repo" }
$Repo = [IO.Path]::GetFullPath($Repo).TrimEnd('\', '/')
if (-not $Out) {
    if (-not $env:USERPROFILE) { Fail 2 'USERPROFILE is not set and no -Out given' }
    $Out = Join-Path $env:USERPROFILE (Join-Path '.claude/tools/sessions/briefs' $Id)
}
try { $Out = [IO.Path]::GetFullPath($Out).TrimEnd('\', '/') } catch { Fail 2 "unusable -Out: $Out" }
if (Test-Path -LiteralPath $Out -PathType Leaf) { Fail 2 "-Out is a file, not a directory: $Out" }
$pickReviewer = Join-Path $PSScriptRoot 'pick-reviewer.ps1'
$psHost = 'powershell.exe'   # the Windows host; pwsh / powershell on a machine without it
foreach ($cand in 'powershell.exe', 'powershell', 'pwsh') { if (Get-Command $cand -ErrorAction SilentlyContinue) { $psHost = $cand; break } }

function Quote-Arg([string]$a) {
    if ($a -eq '') { return '""' }
    $s = [regex]::Replace($a, '(\\*)"', '$1$1\"')
    $s = [regex]::Replace($s, '(\\+)\z', '$1$1')
    if ($s -match '[\s"&|<>^%]') { return '"' + $s + '"' }
    return $s
}

# Runs a program with an explicit argument list; stdout is kept as bytes (at most $cap kept, the true size counted).
function Invoke-Native([string]$file, [string[]]$arguments, [long]$cap = 67108864) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = $file
    $psi.Arguments = ($arguments | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.EnvironmentVariables['GIT_TERMINAL_PROMPT'] = '0'
    $psi.EnvironmentVariables['GIT_OPTIONAL_LOCKS'] = '0'
    $p = [Diagnostics.Process]::Start($psi)
    $errTask = $p.StandardError.ReadToEndAsync()
    $ms = New-Object IO.MemoryStream
    $buf = New-Object byte[] 65536
    $stream = $p.StandardOutput.BaseStream
    [long]$total = 0
    while (($n = $stream.Read($buf, 0, $buf.Length)) -gt 0) {
        $total += $n
        if ($ms.Length -lt $cap) { $ms.Write($buf, 0, [int][Math]::Min([long]$n, $cap - $ms.Length)) }
    }
    $p.WaitForExit()
    $result = [pscustomobject]@{ Code = $p.ExitCode; Bytes = $ms.ToArray(); Total = $total; Err = $errTask.Result }
    $p.Dispose(); $ms.Dispose()
    return $result
}
function Invoke-Git([string[]]$arguments, [long]$cap = 67108864) {
    Invoke-Native 'git' (@('--no-pager', '--no-replace-objects', '--literal-pathspecs', '-C', $Repo) + $arguments) $cap
}
function Git-Text([string[]]$arguments) {
    $r = Invoke-Git $arguments
    if ($r.Code -ne 0) { return $null }
    return $utf8.GetString($r.Bytes).Trim()
}

# ---- repo, main, branch
$probe = Invoke-Git @('rev-parse', '--git-dir')
if ($probe.Code -ne 0) { Fail 4 "not a git repository: $Repo" }
$mainSha = Git-Text @('rev-parse', '--verify', '--end-of-options', 'refs/heads/main^{commit}')
if ($mainSha -notmatch '\A[0-9a-f]{40,64}\z') { Fail 4 'local branch main not found' }
if ($Branch) {
    $branchRef = "refs/heads/$Branch"
}
else {
    $listed = Invoke-Git @('for-each-ref', '--format=%(refname)', "refs/heads/task/$Id", "refs/heads/task/$Id-*")
    if ($listed.Code -ne 0) { Fail 4 'git for-each-ref failed' }
    $found = @($utf8.GetString($listed.Bytes) -split '\r?\n' | Where-Object { $_ })
    if ($found.Count -eq 0) { Fail 4 "no branch task/$Id or task/$Id-* found (pass -Branch)" }
    if ($found.Count -gt 1) { Fail 2 "several branches match task/$Id*: pass -Branch" }
    $branchRef = $found[0]
    $Branch = $branchRef.Substring('refs/heads/'.Length)
}
$branchSha = Git-Text @('rev-parse', '--verify', '--end-of-options', "$branchRef^{commit}")
if ($branchSha -notmatch '\A[0-9a-f]{40,64}\z') { Fail 4 "branch not found: $Branch" }
$base = Git-Text @('merge-base', $mainSha, $branchSha)
if ($base -notmatch '\A[0-9a-f]{40,64}\z') { Fail 4 "no merge-base between main and $Branch" }

# ---- brief sections (read-only, bounded)
$redact = {
    param([string]$t)
    $t = [regex]::Replace($t, '\b\d{6,12}:[A-Za-z0-9_-]{30,}', '[REDACTED]')
    $t = [regex]::Replace($t, '\b(?:sk|ghp|gho|ghs|github_pat|xox[a-z]|AKIA)[-_A-Za-z0-9]{16,}', '[REDACTED]')
    # keys with a prefix (GITHUB_TOKEN, OwnerToken, X_TOKEN), quoted JSON keys and quoted values; the lookbehind keeps it linear
    $t = [regex]::Replace($t, '(?i)((?<![A-Za-z0-9_])[A-Za-z0-9_]*(?:token|secret|passw(?:or)?d|api[_-]?key)"?\s*[=:]\s*)("[^"]*"|''[^'']*''|\S+)', '$1[REDACTED]')
    $t = $t.Replace("`r`n", "`n").Replace("`r", "`n")
    return [regex]::Replace($t, '[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]', '')
}
$briefNote = '(no -Brief given)'
$acceptText = $briefNote; $outText = $briefNote
if ($Brief) {
    if (-not (Test-Path -LiteralPath $Brief -PathType Leaf)) { Fail 2 "brief not found: $Brief" }
    if ((Get-Item -LiteralPath $Brief).Length -gt $maxBriefBytes) { Fail 2 'brief is larger than 1 MB' }
    try { $btext = $strictUtf8.GetString([IO.File]::ReadAllBytes($Brief)) } catch { Fail 2 'brief is unreadable or not UTF-8' }
    $btext = (& $redact $btext.TrimStart([char]0xFEFF))
    $keys = 'Task|Worktree|Agent|Files|Refs|Contracts|Acceptance|Recurring findings|Safety|Gate|Out of scope|Report|Method|Goal|Brief'
    $startRx = '(?i)^\s{0,3}(?:#+\s*)?(?:\*\*)?(?<k>Acceptance|Out of scope)\b'
    $stopRx = "(?i)^(?:#+\s|\*\*)?(?:$keys)\b|^#+\s"
    $secs = @{ 'acceptance' = New-Object System.Text.StringBuilder; 'out of scope' = New-Object System.Text.StringBuilder }
    $cur = $null
    foreach ($line in ($btext -split "`n")) {
        $m = [regex]::Match($line, $startRx)
        if ($m.Success) { $cur = $m.Groups['k'].Value.ToLowerInvariant() }
        elseif ($cur -and [regex]::IsMatch($line, $stopRx)) { $cur = $null }
        if ($cur) { [void]$secs[$cur].AppendLine($line) }
    }
    $fmt = {
        param($sb)
        $t = $sb.ToString().TrimEnd()
        if (-not $t) { return '(not found in the brief)' }
        if ($t.Length -gt $sectionCap) { return $t.Substring(0, $sectionCap) + "`n...[cut at $sectionCap chars]" }
        return $t
    }
    $acceptText = & $fmt $secs['acceptance']
    $outText = & $fmt $secs['out of scope']
}

# ---- changed files: which are reviewable, which are left out
$ns = Invoke-Git @('diff', '--numstat', '-z', '--no-renames', '--no-ext-diff', "$base..$branchSha")
if ($ns.Code -ne 0) { Fail 4 "git diff failed: $($ns.Err.Trim())" }
$allPaths = New-Object System.Collections.Generic.List[string]
$keep = New-Object System.Collections.Generic.List[string]
$excluded = 0; [long]$diffLines = 0
foreach ($rec in ($utf8.GetString($ns.Bytes) -split "`0")) {
    if (-not $rec) { continue }
    $f = $rec.Split([char]9, 3)
    if ($f.Count -lt 3) { continue }
    $path = $f[2]
    $allPaths.Add($path)
    $segs = $path.Replace('\', '/').Split('/')
    $dirs = if ($segs.Count -gt 1) { @($segs[0..($segs.Count - 2)]) } else { @() }
    $generated = $f[0] -eq '-' -or $path -match '(?i)\.lock$' -or @($dirs | Where-Object { $_ -in 'bin', 'obj', 'TestResults', 'node_modules', '.git' }).Count -gt 0
    if ($generated) { $excluded++; continue }
    $keep.Add($path)
    if ($f[0] -match '^\d+$' -and $f[1] -match '^\d+$') { $diffLines += [long]$f[0] + [long]$f[1] }
}

# ---- recommendation (pick-reviewer against main's router; fail closed)
$recommend = 'revisore-sicurezza'; $final = 'opus (fail-closed: no answer from pick-reviewer)'
$why = ''
$oddName = @($allPaths | Where-Object { $_ -match '[,\r\n"'']' -or $_.StartsWith('-') }).Count -gt 0
$argLen = ($allPaths | Measure-Object -Property Length -Sum).Sum
if ($allPaths.Count -eq 0) { $recommend = 'revisore-codice'; $final = 'none'; $why = ' (empty diff)' }
elseif ($oddName) { $why = ' (fail-closed: a path name pick-reviewer cannot classify)' }
elseif ($argLen -gt 20000) { $why = " (fail-closed: $($allPaths.Count) paths exceed the command line)" }
elseif (-not (Test-Path -LiteralPath $pickReviewer -PathType Leaf)) { $why = ' (fail-closed: pick-reviewer.ps1 missing)' }
else {
    $pr = Invoke-Native $psHost (@('-NoProfile', '-File', $pickReviewer, '-Repo', $Repo, '-Base', 'main', '-DiffLines', [string]$diffLines) + @($allPaths))
    $lines = @($utf8.GetString($pr.Bytes) -split '\r?\n' | Where-Object { $_ })
    if ($pr.Code -eq 0 -and $lines.Count -ge 1 -and $lines[0] -in 'revisore-codice', 'revisore-sicurezza', 'both') {
        $recommend = $lines[0]
        $fl = @($lines | Where-Object { $_ -like 'final-review:*' } | Select-Object -First 1)
        $final = if ($fl.Count -ge 1) { ($fl[0] -replace '^final-review:\s*', '') } else { 'none' }
        $why = ''
    }
    else { $why = " (fail-closed: pick-reviewer exit $($pr.Code))" }
}

# ---- stat and diff of the reviewable files only (pathspecs in chunks: the command line is limited)
$statText = '(no reviewable text changes)'; $diffBytes = [byte[]]@(); [long]$diffTotal = 0
if ($keep.Count -gt 0) {
    $statRows = @(); [long]$ins = 0; [long]$del = 0
    foreach ($rec in ($utf8.GetString($ns.Bytes) -split "`0")) {
        $f = $rec.Split([char]9, 3)
        if ($f.Count -lt 3 -or -not $keep.Contains($f[2])) { continue }
        $ins += [long]$f[0]; $del += [long]$f[1]
        $statRows += ' {0} | {1} (+{2} -{3})' -f $f[2], ([long]$f[0] + [long]$f[1]), $f[0], $f[1]
    }
    if ($statRows.Count -gt 400) { $more = $statRows.Count - 400; $statRows = @($statRows[0..399]) + @("... $more more files") }
    $statText = (($statRows + @(" $($keep.Count) file(s) changed, $ins insertions(+), $del deletions(-)")) -join "`n")
    $ms = New-Object IO.MemoryStream
    $chunks = New-Object System.Collections.Generic.List[object]
    $cur = New-Object System.Collections.Generic.List[string]; $curLen = 0
    foreach ($k in $keep) {
        if ($curLen + $k.Length + 3 -gt 16000 -and $cur.Count -gt 0) { $chunks.Add($cur); $cur = New-Object System.Collections.Generic.List[string]; $curLen = 0 }
        $cur.Add($k); $curLen += $k.Length + 3
    }
    if ($cur.Count -gt 0) { $chunks.Add($cur) }
    foreach ($chunk in $chunks) {
        $df = Invoke-Git (@('diff', '-U3', '--no-ext-diff', '--no-textconv', '--no-renames', '--no-color', "$base..$branchSha", '--') + @($chunk)) ($hardCap - $ms.Length)
        if ($df.Code -ne 0) { Fail 4 "git diff failed: $($df.Err.Trim())" }
        $ms.Write($df.Bytes, 0, $df.Bytes.Length); $diffTotal += $df.Total
    }
    $diffBytes = $ms.ToArray(); $ms.Dispose()
}

$limit = [long]$MaxKB * 1024
$truncLine = ''
if ($diffTotal -gt $limit) {
    $cut = [int]$limit
    $i = [Array]::LastIndexOf($diffBytes, [byte]10, [Math]::Min($cut, $diffBytes.Length) - 1)
    if ($i -ge 0) { $cut = $i + 1 }
    $moreKB = [long][Math]::Ceiling(($diffTotal - $cut) / 1024.0)
    $plus = if ($diffTotal -gt $diffBytes.Length) { '+' } else { '' }
    $truncLine = "TRUNCATED: $moreKB$plus more KB, read the files"
    $diffBytes = $diffBytes[0..($cut - 1)]
}
$diffText = & $redact ($utf8.GetString($diffBytes))
$statText = & $redact $statText

# ---- has main moved since the branch base? (PROC4: the reviewer must know the diff may predate current main)
$movedText = (Git-Text @('rev-list', '--count', "$base..$mainSha"))
$containsMain = ($base -eq $mainSha)
$mainLog = if ($movedText -match '\A[1-9]\d*\z') { (Git-Text @('log', '--oneline', '--no-decorate', '-n', '10', "$base..$mainSha")) } else { '' }
$mainLog = & $redact ([string]$mainLog)

$sb = New-Object System.Text.StringBuilder
[void]$sb.AppendLine("# Review pack $Id ($Branch)")
[void]$sb.AppendLine('Generated by scripts/review-pack.ps1 (no AI). Secrets redacted; bin/obj/TestResults/node_modules/*.lock/binary paths excluded: ' + $excluded + ' path(s).')
[void]$sb.AppendLine("Recommended reviewer: $recommend$why")
[void]$sb.AppendLine("Final review: $final")
[void]$sb.AppendLine("Branch contains current main: $(if ($containsMain) { 'yes' } else { 'NO - main moved, run git log ' + $base.Substring(0, 12) + '..main and check overlap' })")
[void]$sb.AppendLine("Commits on main since the branch base: $movedText")
if ($mainLog) { [void]$sb.AppendLine("git log --oneline $($base.Substring(0, 12))..main (max 10):"); [void]$sb.AppendLine($mainLog) }
[void]$sb.AppendLine('')
[void]$sb.AppendLine('## Acceptance (from the brief)')
[void]$sb.AppendLine($acceptText)
[void]$sb.AppendLine('')
[void]$sb.AppendLine('## Out of scope (from the brief)')
[void]$sb.AppendLine($outText)
[void]$sb.AppendLine('')
[void]$sb.AppendLine("## git diff --stat main..$Branch (left side = merge-base $($base.Substring(0, 12)))")
[void]$sb.AppendLine($statText)
[void]$sb.AppendLine('')
[void]$sb.AppendLine('## Diff')
[void]$sb.Append($diffText)
if ($diffText -and -not $diffText.EndsWith("`n")) { [void]$sb.AppendLine('') }
if ($truncLine) { [void]$sb.AppendLine($truncLine) }
if ($RedProof) {
    $rpScript = Join-Path $PSScriptRoot 'red-proof.ps1'
    $rpHead = '## Red proof (scripts/red-proof.ps1, not run)'; $rpBody = 'not run: scripts/red-proof.ps1 not found'
    if (Test-Path -LiteralPath $rpScript -PathType Leaf) {
        $rpArgs = @('-NoProfile', '-File', $rpScript, '-Repo', $Repo, '-Base', $base, '-Head', $branchSha)
        if ($Brief) { $rpArgs += @('-Brief', $Brief) }
        try {
            $rp = Invoke-Native $psHost $rpArgs
            $rpHead = "## Red proof (scripts/red-proof.ps1, exit $($rp.Code))"
            if ($rp.Code -eq 0 -or $rp.Code -eq 1) {
                $rpLines = @((& $redact ($utf8.GetString($rp.Bytes))) -split "`n" | Where-Object { $_ })
                if ($rpLines.Count -gt 200) { $rpLines = @($rpLines[0..199]) + @("... $($rpLines.Count - 200) more lines") }
                $rpBody = $rpLines -join "`n"
            }
            else { $rpBody = 'not run: ' + (& $redact (([string]$rp.Err).Trim() -split "`n" | Select-Object -First 1)) }
        }
        catch { $rpBody = 'not run: ' + (& $redact $_.Exception.Message) }
    }
    [void]$sb.AppendLine('')
    [void]$sb.AppendLine($rpHead)
    [void]$sb.AppendLine($rpBody)
}
$packBytes = $utf8.GetBytes($sb.ToString().Replace("`r`n", "`n"))   # AppendLine uses the platform newline; the pack is LF only

# ---- write (atomic: temp file in -Out, then move over the target)
$target = Join-Path $Out "review-$Id.md"
$tmpFile = $null
try {
    New-Item -ItemType Directory -Force -Path $Out | Out-Null
    $tmpFile = Join-Path $Out (".review-$Id-" + [Guid]::NewGuid().ToString('N').Substring(0, 8) + '.tmp')
    [IO.File]::WriteAllBytes($tmpFile, $packBytes)
    if (Test-Path -LiteralPath $target) { [IO.File]::Replace($tmpFile, $target, [NullString]::Value) } else { [IO.File]::Move($tmpFile, $target) }
    $tmpFile = $null
}
catch { Fail 2 "cannot write the pack under ${Out}: $($_.Exception.Message)" }
finally { if ($tmpFile -and (Test-Path -LiteralPath $tmpFile)) { Remove-Item -LiteralPath $tmpFile -Force -ErrorAction SilentlyContinue } }
Write-Output "$target $($packBytes.Length) bytes"
exit 0
