<#
.SYNOPSIS
  Chooses the independent reviewer for a diff from the touched paths (no AI): revisore-codice | revisore-sicurezza | both.
.DESCRIPTION
  The security triggers are read from the machine-readable lines of docs/process/SECURITY-PATHS.txt, the ONE shared list
  (`security-dirs:`, `security-files:`, `security-prefixes:`; also cited by .claude/rules/security.md and the skill). With
  -Repo/-FromGit they are read from `<Base>:docs/process/SECURITY-PATHS.txt` via git show (the reviewed branch cannot weaken
  its own router); run it from the main checkout: `scripts/pick-reviewer.ps1 -Repo <worktree> -FromGit`. Hard-coded floor:
  any diff touching scripts/pick-reviewer.ps1, the skill file or the list file is always security. Unreadable or missing lists fail closed (exit 2), never "revisore-codice".
  A path is security-relevant when (after normalising `\`, `./`, `..`; case-insensitive)
    - a directory segment equals a security-dirs token, or its file name starts with a token (flat test files such as
      BackupServiceTests.cs; over-triggering only costs an extra review), or
    - the file name is in security-files (Program.cs CLI verbs, owner-auth middleware, panel login), or
    - it starts with a security-prefixes entry (hooks, settings, git hooks).
  Docs (*.md, docs/**) are neutral, but the prefixes are evaluated first (the router, agents, rules, AGENTS.md and CLAUDE.md protect themselves).
  Input paths starting with a quote (git-escaped names) fail closed (exit 2); -FromGit uses `diff -z --no-renames`. All relevant paths security -> revisore-sicurezza; a mix -> both; none -> revisore-codice.
  With -DiffLines (or -FromGit) a second line `final-review: opus (...)|none` applies F5: the whole-branch opus review only
  for security diffs or diffs above 1000 lines.
  Process v2 (risk-based review): the LAST line is always `REVIEWER: <none|revisore-codice|revisore-sicurezza> (<reason>)`.
  Security path, or any failure (unreadable list, no paths, quoted name, unreadable diff) => revisore-sicurezza (failures
  still exit 2). A changed line (+ or -) with a token/XSS pattern in a *Panel.cs or any src/Ryzhuk.Assistant.Api/**/*.cs
  => revisore-sicurezza. Only docs/*.md and tests (tests/**, scripts/tests/**) => none. Non-trivial src (or src/panel without diff content to inspect), gate scripts off the
  security list and any other path => revisore-codice. -DiffFile <unified diff> supplies the paths and the changed lines
  (src whose changed lines are only blank or `//` comments is trivial); an unreadable diff (missing, over 20 MB, NUL,
  invalid UTF-8, no `diff --git` header, git-quoted name) fails closed. The first line keeps the legacy verdict
  (revisore-codice|revisore-sicurezza|both) for scripts/review-pack.ps1.
.EXAMPLE
  powershell -NoProfile -File scripts/pick-reviewer.ps1 src/A/Policy/X.cs tests/B/XTests.cs
  powershell -NoProfile -File scripts/pick-reviewer.ps1 -FromGit            # main...HEAD of this checkout
  powershell -NoProfile -File scripts/pick-reviewer.ps1 -DiffFile C:\tmp\task.diff
#>
[CmdletBinding()]
param(
    [Alias('ListPath')][string]$SkillPath,    # explicit list file (self-test / manual override); default docs/process/SECURITY-PATHS.txt
    [string]$Repo,
    [switch]$FromGit,
    [string]$Base = 'main',
    [int]$DiffLines = -1,
    [string]$DiffFile,
    [Parameter(ValueFromRemainingArguments = $true, Position = 0)][string[]]$Paths
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$skillRel = '.claude/skills/ryzhuk-task/SKILL.md'
$listRel = 'docs/process/SECURITY-PATHS.txt'
$jsonRel = 'docs/process/reviewer-routing.json'

function Clean([string]$s, [int]$cap = 160) {
    $c = [regex]::Replace([string]$s, '[\x00-\x1f\x7f]', '?')
    if ($c.Length -gt $cap) { $c = $c.Substring(0, $cap) + '...' }
    $c
}
# Fail closed: every failure still names the strictest reviewer on the REVIEWER line (process v2), then exits 2.
function Fail([string]$msg) {
    [Console]::Error.WriteLine("pick-reviewer: $msg")
    [Console]::Out.WriteLine("REVIEWER: revisore-sicurezza (fail-closed: $(Clean $msg))")
    exit 2
}

# The branch under review must not weaken its own router: with -Repo or -FromGit the lists come from `$Base:docs/process/SECURITY-PATHS.txt`
# (git show), never from the reviewed working copy; run this script from the main checkout (`-Repo <worktree> -FromGit`).
$useBase = [bool]$Repo -or $FromGit.IsPresent
if (-not $Repo) { $Repo = $repoRoot }
if ($SkillPath) { $useBase = $false }   # explicit file (self-test / manual override)

# Base is resolved ONCE, to a commit SHA of refs/heads/<Base> only (a tag/other ref named like the base, option-like or
# revision-syntax names cannot redirect it); every git call ignores refs/replace (--no-replace-objects).
$baseSha = $null
if ($useBase -or $FromGit) {
    if ($Base -notmatch '^[A-Za-z0-9._/-]+$' -or $Base.StartsWith('-')) { Fail "invalid base branch name: $Base" }
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $baseSha = ((& git --no-replace-objects -C $Repo rev-parse --verify --end-of-options "refs/heads/$Base^{commit}" 2>$null) -join '').Trim()
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prevEap
    if ($code -ne 0 -or $baseSha -notmatch '^[0-9a-f]{40,64}$') { Fail "base branch refs/heads/$Base not found in $Repo" }
}
# Process v2: BOTH lists are read and their UNION is used (docs/process/reviewer-routing.json and SECURITY-PATHS.txt), so they
# cannot drift into a weaker router. A list that is present but unreadable, empty or invalid fails closed; a list that is absent
# is skipped as long as at least one is present. An explicit -SkillPath reads that one file only (self-test / manual override).
$sources = New-Object System.Collections.Generic.List[object]
function AddSource([string]$label, [string]$text) {
    if (-not $text -or -not $text.Trim()) { Fail "empty security list: $label" }
    $json = $null
    if ($text.TrimStart([char]0xFEFF).TrimStart().StartsWith('{')) {
        try { $json = $text.TrimStart([char]0xFEFF) | ConvertFrom-Json } catch { Fail "invalid JSON in $label" }
    }
    $sources.Add([pscustomobject]@{ Label = $label; Text = $text; Json = $json })
}
if ($useBase) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    foreach ($rel in @($jsonRel, $listRel)) {
        $t = ((& git --no-replace-objects -C $Repo show "${baseSha}:$rel" 2>$null) -join "`n")
        if ($LASTEXITCODE -eq 0) { AddSource "${Base}:$rel" $t }
    }
    if ($sources.Count -eq 0) {
        # Migration only: a Base that predates both list files still carries the same three lines in the skill file.
        $t = ((& git --no-replace-objects -C $Repo show "${baseSha}:$skillRel" 2>$null) -join "`n")
        if ($LASTEXITCODE -eq 0) { AddSource "${Base}:$skillRel" $t }
    }
    $ErrorActionPreference = $prevEap
    if ($sources.Count -eq 0) { Fail "cannot read ${Base}:$listRel from $Repo (git show failed)" }
}
else {
    $files = if ($SkillPath) { @($SkillPath) } else { @((Join-Path $repoRoot $jsonRel), (Join-Path $repoRoot $listRel)) }
    foreach ($f in $files) {
        if (-not (Test-Path -LiteralPath $f -PathType Leaf)) {
            if ($SkillPath) { Fail "security list file not found: $f" }
            continue
        }
        try { $t = Get-Content -LiteralPath $f -Raw -Encoding UTF8 } catch { Fail "cannot read security list: $f" }
        AddSource $f $t
    }
    if ($sources.Count -eq 0) { Fail "security list file not found: $(Join-Path $repoRoot $listRel)" }
}

# Hard-coded floor, independent of any list: the router, both list files and the skill that cites it are always security.
$floor = @('scripts/pick-reviewer.ps1', $skillRel, $listRel, $jsonRel)

# --- security lists (fail closed), union over all sources ---
function SourceList($src, [string]$key) {
    $label = $src.Label
    if ($null -ne $src.Json) {
        $jt = @($src.Json.$key | ForEach-Object { [string]$_ } | Where-Object { $_ })
        if ($jt.Count -eq 0) { Fail "no '${key}' array (or empty) in $label" }
        foreach ($t in $jt) { if ($t -notmatch '^[A-Za-z0-9_.\-/]+$') { Fail "bad token '$t' in '${key}'" } }
        return $jt
    }
    $m =[regex]::Match($src.Text, "(?im)^\s*(?:[-*]\s*)?``?$key``?\s*:\s*(?<v>.+)$")
    if (-not $m.Success) { Fail "no '${key}:' line in $label" }
    $tokens = @($m.Groups['v'].Value -replace '`', '' -split '[\s|,]+' | Where-Object { $_ })
    if ($tokens.Count -eq 0) { Fail "'${key}:' is empty in $label" }
    foreach ($t in $tokens) { if ($t -notmatch '^[A-Za-z0-9_.\-/]+$') { Fail "bad token '$t' in '${key}:'" } }
    $tokens
}
function SkillList([string]$key) {
    $all = New-Object System.Collections.Generic.List[string]
    foreach ($src in $sources) { foreach ($t in @(SourceList $src $key)) { if (-not $all.Contains($t)) { $all.Add($t) } } }
    @($all)
}
$secDirs = SkillList 'security-dirs'
$secFiles = SkillList 'security-files'
$secPrefixes = SkillList 'security-prefixes'

function Normalize([string]$p) {
    $stack = New-Object System.Collections.Generic.List[string]
    foreach ($seg in ($p.Replace('\', '/') -split '/')) {
        if (-not $seg -or $seg -eq '.') { continue }
        if ($seg -eq '..') { if ($stack.Count -gt 0) { $stack.RemoveAt($stack.Count - 1) }; continue }
        $stack.Add($seg)
    }
    , $stack.ToArray()   # unary comma: a one-segment path must stay an array
}

# --- input paths ---
$list = New-Object System.Collections.Generic.List[string]
if ($FromGit) {
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    # -z: NUL-separated, never quoted/escaped; --no-renames: a rename lists BOTH the old and the new path
    $raw = (& git --no-replace-objects -C $Repo -c core.quotepath=off diff --name-only -z --no-renames "$baseSha...HEAD" 2>$null) -join "`n"
    if ($LASTEXITCODE -ne 0) { $ErrorActionPreference = $prev; Fail "git diff $Base...HEAD failed" }
    $names = @($raw -split "`0|`n" | Where-Object { $_ })
    if ($DiffLines -lt 0) {
        $sum = 0
        foreach ($row in @(& git --no-replace-objects -C $Repo diff --numstat "$baseSha...HEAD" 2>$null)) {
            $f = "$row".Split("`t"); if ($f.Count -ge 2 -and $f[0] -match '^\d+$') { $sum += [int]$f[0] + [int]$f[1] }
        }
        $DiffLines = $sum
    }
    $ErrorActionPreference = $prev
    foreach ($n in $names) { $list.Add("$n") }
}
# -DiffFile: paths and changed lines from a unified diff; anything unreadable fails closed (security review).
$diffContent = @{}   # normalised path -> list of changed lines with their +/- prefix (case-insensitive keys)
if ($DiffFile) {
    if (-not (Test-Path -LiteralPath $DiffFile -PathType Leaf)) { Fail "unreadable diff: file not found: $DiffFile" }
    $len = (Get-Item -LiteralPath $DiffFile).Length
    if ($len -gt 20MB) { Fail "unreadable diff: $len bytes is over the 20 MB cap" }
    try { $bytes = [IO.File]::ReadAllBytes($DiffFile) } catch { Fail "unreadable diff: $($_.Exception.Message)" }
    if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { Fail 'unreadable diff: NUL byte' }
    try { $dtext = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($bytes) } catch { Fail 'unreadable diff: invalid UTF-8' }
    if ($dtext.Length -gt 0 -and $dtext[0] -eq [char]0xFEFF) { $dtext = $dtext.Substring(1) }
    $headers = 0; $inHunk = $false; $blockPaths = New-Object System.Collections.Generic.List[string]; $hdrPaths = @()
    $flush = {
        if ($blockPaths.Count -gt 0) { $use = @($blockPaths) } elseif ($null -ne $hdrPaths) { $use = @($hdrPaths) } else { Fail "unreadable diff: ambiguous header without ---/+++ or rename/copy lines: $hdrLine" }
        foreach ($bp in $use) { $list.Add($bp) }
    }
    foreach ($dl in ($dtext -split "`r?`n")) {
        if ($dl.StartsWith('diff --git ')) {
            if ($headers -gt 0) { & $flush }
            $headers++; $inHunk = $false; $blockPaths.Clear()
            $rest = $dl.Substring(11)
            if ($rest.StartsWith('"')) { Fail "unreadable diff: git-quoted path in $(Clean $dl)" }
            if (-not $rest.StartsWith('a/') -or -not $rest.Contains(' b/')) { Fail "unreadable diff: malformed header $(Clean $dl)" }
            # Review fix 3: the header names are trusted only when both halves are the same path ("a/P b/P"); a rename, copy or
            # spaced path is ambiguous there and must come from ---/+++ or rename/copy lines, else the block fails closed.
            $hdrPaths = $null; $hdrLine = Clean $dl
            if ($rest.Length -gt 5 -and (($rest.Length - 5) % 2) -eq 0) { $hp = $rest.Substring(2, ($rest.Length - 5) / 2); if ($rest -ceq "a/$hp b/$hp") { $hdrPaths = @($hp) } }
            continue
        }
        if ($headers -eq 0) { continue }
        if (-not $inHunk -and ($dl.StartsWith('--- ') -or $dl.StartsWith('+++ '))) {
            $name = $dl.Substring(4).TrimEnd("`t")
            if ($name.StartsWith('"')) { Fail "unreadable diff: git-quoted path in $(Clean $dl)" }
            if ($name -ne '/dev/null') {
                if ($name -match '^[ab]/') { $name = $name.Substring(2) }
                $blockPaths.Add($name)
            }
            continue
        }
        if (-not $inHunk -and $dl -match '^(rename|copy) (from|to) (?<p>.+)$') {
            $rp = $Matches['p'].TrimEnd("`t")
            if ($rp.StartsWith('"')) { Fail "unreadable diff: git-quoted path in $(Clean $dl)" }
            $blockPaths.Add($rp); continue
        }
        if ($dl.StartsWith('@@')) { $inHunk = $true; continue }
        if ($inHunk -and ($dl.StartsWith('+') -or $dl.StartsWith('-'))) {
            foreach ($bp in @($(if ($blockPaths.Count -gt 0) { $blockPaths } else { $hdrPaths }))) {
                $key = (Normalize $bp) -join '/'
                if (-not $diffContent.ContainsKey($key)) { $diffContent[$key] = New-Object System.Collections.Generic.List[string] }
                $diffContent[$key].Add($dl)
            }
        }
    }
    if ($headers -eq 0) { Fail 'unreadable diff: no "diff --git" header' }
    & $flush
}
foreach ($p in $Paths) { foreach ($piece in ($p -split "[`r`n,]+")) { if ($piece.Trim()) { $list.Add($piece.Trim()) } } }
if ($list.Count -eq 0) { Fail 'no paths (pass paths or -FromGit)' }
foreach ($n in $list) { if ($n.StartsWith('"') -or $n.StartsWith("'")) { Fail "quoted (git-escaped) path, cannot classify: $n" } }


function IsSecurity([string[]]$segs) {
    if ($segs.Count -eq 0) { return $false }
    $file = $segs[$segs.Count - 1]
    $joined = ($segs -join '/') + '/'
    foreach ($pre in $floor) { if ($joined.TrimEnd('/').Equals($pre, 'OrdinalIgnoreCase')) { return $true } }
    foreach ($pre in $secPrefixes) { if ($joined.StartsWith($pre.TrimEnd('/') + '/', 'OrdinalIgnoreCase') -or $joined.TrimEnd('/').Equals($pre.TrimEnd('/'), 'OrdinalIgnoreCase')) { return $true } }
    foreach ($f in $secFiles) { if ($file.Equals($f, 'OrdinalIgnoreCase')) { return $true } }
    if ($segs[0] -notin 'src', 'tests') { return $false }
    for ($i = 0; $i -lt $segs.Count - 1; $i++) { foreach ($d in $secDirs) { if ($segs[$i].Equals($d, 'OrdinalIgnoreCase')) { return $true } } }
    foreach ($d in $secDirs) { if ($file.StartsWith($d, 'OrdinalIgnoreCase')) { return $true } }
    $false
}

# Process v2 risk class of a non-security path: 'none' (docs, tests), 'sicurezza' (panel diff line, added or removed, with a
# token/XSS/escaping pattern) or 'codice' (every other script, src and panel change; review fixes 1, 4, 5). Gate scripts that are not on the security list (scripts/gate-tier.ps1 $scriptsDeny) still get a code review.
$gateScripts = @('scripts/select-tests.ps1', 'scripts/coverage-threshold.txt', 'scripts/cloud-notify.sh', 'scripts/prev-check.ps1', 'scripts/docs-sync.ps1', 'scripts/summarize-failure.ps1')
$xssRx = '(?i)innerHTML|outerHTML|insertAdjacentHTML|document\.write|\beval\s*\(|new\s+Function|localStorage|sessionStorage|document\.cookie|token|authorization|bearer|javascript:|srcdoc|DOMParser|createContextualFragment|textContent|innerText|<script\b[^>]*\bsrc\s*=|\bfetch\s*\(|authHeaders|\bon(click|load|error|mouse[a-z]*|key[a-z]*|submit|change|input|focus|blur|toggle)\s*='
function RiskOf([string[]]$segs) {
    $rel = $segs -join '/'
    $file = $segs[$segs.Count - 1]
    $changed = $null
    if ($diffContent.ContainsKey($rel)) { $changed = $diffContent[$rel] }
    if ($segs[0] -eq 'docs' -or $file -match '(?i)\.md$') { return @('none', 'docs') }
    if ($segs[0] -eq 'tests' -or ($segs.Count -ge 3 -and $segs[0] -eq 'scripts' -and $segs[1] -eq 'tests')) { return @('none', 'tests') }
    if ($segs[0] -eq 'scripts') {
        foreach ($g in $gateScripts) { if ($rel.Equals($g, 'OrdinalIgnoreCase')) { return @('codice', "gate script $rel") } }
        return @('codice', "script $rel")
    }
    if ($segs[0] -eq 'src') {
        # Review-2 fix 4: the owner-token panel code also lives outside *Panel.cs (DashboardEndpoints.cs), so the token/XSS scan of
        # the changed lines (+ and -) covers every *.cs under src/Ryzhuk.Assistant.Api/ and every *Panel.cs anywhere under src/.
        $isApi = $segs.Count -ge 3 -and $segs[1].Equals('Ryzhuk.Assistant.Api', 'OrdinalIgnoreCase') -and $file -match '(?i)\.cs$'
        if ($isApi -or $file -match '(?i)Panel\.cs$') {
            if ($null -ne $changed) { foreach ($c in $changed) { if ($c -match $xssRx) { return @('sicurezza', "panel/api token/XSS pattern: $rel") } } }
            return @('codice', "panel/api: $rel")
        }
        return @('codice', "src: $rel")
    }
    return @('codice', "unclassified path: $rel")
}

$sec = 0; $other = 0; $firstSec = $null; $codiceWhy = $null; $noneWhy = New-Object System.Collections.Generic.List[string]
foreach ($p in $list) {
    $segs = Normalize $p
    if ($segs.Count -eq 0) { continue }
    if (IsSecurity $segs) { $sec++; if (-not $firstSec) { $firstSec = $segs -join '/' }; continue }
    $risk = RiskOf $segs
    if ($risk[0] -eq 'sicurezza') { $sec++; if (-not $firstSec) { $firstSec = $risk[1] }; continue }
    if ($risk[0] -eq 'codice') { if (-not $codiceWhy) { $codiceWhy = $risk[1] } }
    elseif (-not $noneWhy.Contains($risk[1])) { $noneWhy.Add($risk[1]) }
    if ($segs[0] -eq 'docs' -or $segs[$segs.Count - 1] -match '(?i)\.md$') { continue }
    $other++
}

$reviewer = if ($sec -gt 0 -and $other -gt 0) { 'both' } elseif ($sec -gt 0) { 'revisore-sicurezza' } else { 'revisore-codice' }
Write-Output $reviewer
if ($DiffLines -ge 0) {
    if ($sec -gt 0) { Write-Output 'final-review: opus (security-relevant paths)' }
    elseif ($DiffLines -gt 1000) { Write-Output "final-review: opus (diff $DiffLines lines > 1000)" }
    else { Write-Output 'final-review: none' }
}
if ($FromGit) {
    # PROC4: has the base moved since the branch point? Extra lines AFTER the verdict (consumers read line 1 and final-review:)
    $mb = ((& git --no-replace-objects -C $Repo merge-base $baseSha HEAD 2>$null) -join '').Trim()
    $cnt = ((& git --no-replace-objects -C $Repo rev-list --count "$mb..$baseSha" 2>$null) -join '').Trim()
    if ($mb -match '^[0-9a-f]{40,64}$' -and $cnt -match '^\d+$') {
        Write-Output ("main-moved: $cnt commit(s) on $Base since the branch base; branch contains current ${Base}: " + $(if ($mb -eq $baseSha) { 'yes' } else { 'NO' }))
        if ([int]$cnt -gt 0) { foreach ($l in @(& git --no-replace-objects -C $Repo log --oneline --no-decorate -n 5 "$mb..$baseSha" 2>$null)) { Write-Output "  $l" } }
    }
    else { Write-Output 'main-moved: unknown (merge-base failed)' }
}
# Process v2: the last line is the risk-based verdict.
if ($sec -gt 0) { Write-Output "REVIEWER: revisore-sicurezza (security path: $(Clean $firstSec))" }
elseif ($codiceWhy) { Write-Output "REVIEWER: revisore-codice ($(Clean $codiceWhy))" }
elseif ($noneWhy.Count -gt 0) { Write-Output "REVIEWER: none ($(Clean ($noneWhy -join ', ')))" }
else { Write-Output 'REVIEWER: revisore-sicurezza (fail-closed: no classifiable path)' }
exit 0
