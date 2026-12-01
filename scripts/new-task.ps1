<#
.SYNOPSIS
  One-call task start (AUTO1-A): worktree + branch from LOCAL main + job dir with a brief.md skeleton. No AI, no push.

.DESCRIPTION
  Creates `.claude/worktrees/<Slug>` on a new branch `task/<Id>-<Slug>` from local main (or -Base), checks that main is an
  ancestor of the new HEAD, copies `docs/process/briefs/<Type>.md` to `<JobDir>/brief.md` (default
  `~/.claude/tools/sessions/briefs/<Id>`), fills {{ID}} and the worktree path, appends the RECURRING-FINDINGS checklist
  and, with -Refs, the scripts/context-pack.ps1 output, then runs scripts/lint-brief.ps1 on it. A fresh template still has
  other {{placeholders}}: that is reported as `lint: TEMPLATE (...)`, not as an error.
  Must run against the MAIN checkout root (-Repo, default: the repo that holds this script).

  Output is exactly 5 lines: branch, worktree, brief, lint, next. A reason goes to stderr on failure.
  Exit 0 ok | 2 bad arguments or unreadable template/checklist | 3 worktree, branch or brief already exists | 4 git failure
  or main is not an ancestor of the new HEAD (the new branch and worktree are rolled back).

.EXAMPLE
  powershell -NoProfile -File scripts/new-task.ps1 -Id AUTO1 -Slug auto1 -Type script -Refs scripts/close-task.ps1:1-40
#>
param(
    [string]$Id,
    [string]$Slug,
    [string]$Type = 'feature',
    [string]$Repo,
    [string]$JobDir,
    [string[]]$Refs,
    [string]$Base = 'main'
)

$ErrorActionPreference = 'Stop'
# Defaults are set after param(): $PSScriptRoot is not reliable in param defaults on Windows PowerShell 5.1.
if (-not $Repo) { $Repo = Split-Path $PSScriptRoot -Parent }

function Fail([int]$code, [string]$message) {
    [Console]::Error.WriteLine("new-task: $message")
    exit $code
}

function Invoke-Git([string[]]$arguments) {
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $out = @(& git -C $script:Repo @arguments 2>&1 | ForEach-Object { "$_" })
        return [pscustomobject]@{ Code = $LASTEXITCODE; Output = $out }
    }
    finally { $ErrorActionPreference = $previous }
}

# Ids and slugs become a branch name and a directory name: ASCII only, no '..', no git/Windows special names.
function Test-Token([string]$value) {
    if (-not $value) { return $false }
    if (-not [regex]::IsMatch($value, '\A[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z')) { return $false }
    if ($value.Contains('..') -or $value.EndsWith('.') -or $value.EndsWith('.lock', [StringComparison]::OrdinalIgnoreCase)) { return $false }
    if ([regex]::IsMatch($value, '\A(?i:con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?\z')) { return $false }
    return $true
}

# ---- arguments (nothing is created before every check below passed)
if (-not (Test-Token $Id)) { Fail 2 "bad -Id (ASCII letters, digits, . _ -; 1-64 chars; no '..'): '$Id'" }
if (-not (Test-Token $Slug)) { Fail 2 "bad -Slug (ASCII letters, digits, . _ -; 1-64 chars; no '..'): '$Slug'" }
if (@('script', 'feature', 'bugfix', 'panel-ui', 'red-tests') -cnotcontains $Type) { Fail 2 "bad -Type '$Type' (script|feature|bugfix|panel-ui|red-tests)" }
if (-not [regex]::IsMatch($Base, '\A[A-Za-z0-9][A-Za-z0-9._/-]{0,100}\z') -or $Base.Contains('..')) { Fail 2 "bad -Base: '$Base'" }
if (-not (Test-Path -LiteralPath $Repo -PathType Container)) { Fail 2 "repo directory not found: $Repo" }
$items = @()
foreach ($r in @($Refs)) {
    foreach ($piece in ([string]$r -split "[,`r`n]")) {
        $t = $piece.Trim()
        if (-not $t) { continue }
        if ($t.StartsWith('-')) { Fail 2 "bad -Refs item (starts with '-'): '$t'" }
        $items += $t
    }
}

$Repo = [IO.Path]::GetFullPath($Repo).TrimEnd('\', '/')
$briefPath = $null
try {
    if ($JobDir) {
        if (-not [IO.Path]::IsPathRooted($JobDir)) { Fail 2 "-JobDir must be an absolute path: $JobDir" }
        $JobDir = [IO.Path]::GetFullPath($JobDir).TrimEnd('\', '/')
    }
    else {
        $userHome = $env:USERPROFILE
        if (-not $userHome) { Fail 2 'USERPROFILE is not set and no -JobDir given' }
        $JobDir = [IO.Path]::GetFullPath((Join-Path $userHome (Join-Path '.claude/tools/sessions/briefs' $Id)))
    }
    $briefPath = Join-Path $JobDir 'brief.md'
}
catch { Fail 2 "unusable -JobDir '$JobDir': $($_.Exception.Message)" }

# ---- repo: the main checkout root with a local main branch
$gitDir = Invoke-Git @('rev-parse', '--git-dir')
if ($gitDir.Code -ne 0) { Fail 4 "not a git repository: $Repo" }
if (($gitDir.Output | Select-Object -First 1) -ne '.git') { Fail 4 "$Repo is not the root of the main checkout (run from the main checkout or pass -Repo)" }
if ((Invoke-Git @('rev-parse', '--verify', '--quiet', 'refs/heads/main')).Code -ne 0) { Fail 4 'local branch main not found' }
if ((Invoke-Git @('rev-parse', '--verify', '--quiet', "refs/heads/$Base")).Code -ne 0) { Fail 4 "base branch not found: $Base" }

$branch = "task/$Id-$Slug"
if ((Invoke-Git @('check-ref-format', '--branch', $branch)).Code -ne 0) { Fail 2 "not a valid branch name: $branch" }
$worktreesRoot = [IO.Path]::GetFullPath((Join-Path $Repo '.claude/worktrees'))
$worktree = [IO.Path]::GetFullPath((Join-Path $worktreesRoot $Slug))
if (-not $worktree.StartsWith($worktreesRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { Fail 2 'worktree path escapes .claude/worktrees' }

# ---- already exists: refuse, change nothing
if ((Invoke-Git @('rev-parse', '--verify', '--quiet', "refs/heads/$branch")).Code -eq 0) { Fail 3 "branch already exists: $branch" }
if (Test-Path -LiteralPath $worktree) { Fail 3 "worktree path already exists: $worktree" }
if (Test-Path -LiteralPath $briefPath) { Fail 3 "brief already exists: $briefPath" }

# ---- build the whole brief text first (read-only), so a bad template or checklist stops before anything is created
$maxBytes = 1MB
function Read-Text([string]$path, [string]$what) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { Fail 2 "$what not found: $path" }
    if ((Get-Item -LiteralPath $path).Length -gt $maxBytes) { Fail 2 "$what is larger than 1 MB: $path" }
    try { $t = [IO.File]::ReadAllText($path, (New-Object System.Text.UTF8Encoding($false, $true))) }
    catch { Fail 2 "$what is unreadable or not UTF-8: $path" }
    return $t.TrimStart([char]0xFEFF).Replace([string][char]0, '').Replace("`r`n", "`n").Replace("`r", "`n")
}

$template = Read-Text (Join-Path $Repo "docs/process/briefs/$Type.md") 'brief template'
$template = $template.Replace('{{ID}}', $Id).Replace('{{absolute path}}', $worktree)
$template = $template.Replace('{{paste docs/process/RECURRING-FINDINGS.md checklist}}', '(checklist appended at the end of this brief)')

$findings = Read-Text (Join-Path $Repo 'docs/process/RECURRING-FINDINGS.md') 'RECURRING-FINDINGS.md'
$wanted = if ($Type -eq 'script') { @('Always', 'Gates and scripts') } else { @('Always', 'Tests') }
$picked = New-Object System.Collections.Generic.List[string]
foreach ($name in $wanted) {
    $m = [regex]::Match($findings, "(?ms)^## $([regex]::Escape($name))\s*\n(?<body>.*?)(?=^## |\z)")
    if (-not $m.Success -or -not $m.Groups['body'].Value.Trim()) { Fail 2 "RECURRING-FINDINGS.md has no section '$name'" }
    $picked.Add("### $name")
    $picked.Add($m.Groups['body'].Value.Trim())
}

$refsText = ''
if ($items.Count -gt 0) {
    $contextPack = Join-Path $PSScriptRoot 'context-pack.ps1'
    if (-not (Test-Path -LiteralPath $contextPack -PathType Leaf)) { Fail 2 "context-pack.ps1 not found next to this script: $contextPack" }
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $packed = @(& powershell -NoProfile -File $contextPack -Root $Repo @items 2>$null | ForEach-Object { "$_" })   # exit 1 = unresolved items: still listed
    $ErrorActionPreference = $previous
    $refsText = "`n## Refs (context-pack output)`n" + ($packed -join "`n") + "`n"
}

$brief = $template.TrimEnd() + "`n`n## RECURRING-FINDINGS checklist (tick each in the report; for a slice that gates anything also take 'Security-relevant slices' from docs/process/RECURRING-FINDINGS.md)`n" + ($picked -join "`n") + "`n" + $refsText

# ---- create
function Remove-Created {
    $null = Invoke-Git @('worktree', 'remove', '--force', $worktree)
    if (Test-Path -LiteralPath $worktree) { $null = Invoke-Git @('worktree', 'prune') }
    $null = Invoke-Git @('branch', '-D', $branch)
}

$add = Invoke-Git @('worktree', 'add', '-b', $branch, $worktree, $Base)
if ($add.Code -ne 0) {
    if ((Invoke-Git @('rev-parse', '--verify', '--quiet', "refs/heads/$branch")).Code -eq 0) { Remove-Created }
    Fail 4 "git worktree add failed: $($add.Output | Select-Object -Last 1)"
}
$anc = Invoke-Git @('merge-base', '--is-ancestor', 'main', $branch)
if ($anc.Code -ne 0) {
    Remove-Created
    Fail 4 "main is not an ancestor of $branch (base '$Base' is behind main); worktree and branch removed"
}

try {
    New-Item -ItemType Directory -Force -Path $JobDir | Out-Null
    $stream = [IO.File]::Open($briefPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write, [IO.FileShare]::None)
    try {
        $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($brief)
        $stream.Write($bytes, 0, $bytes.Length)
    }
    finally { $stream.Dispose() }
}
catch {
    Remove-Created
    Fail 4 "cannot write the brief: $($_.Exception.Message); worktree and branch removed"
}

# ---- lint (a template that still has {{placeholders}} is expected to fail)
$lintLine = 'lint: SKIPPED (lint-brief.ps1 not found)'
$lintOk = $false
$lintScript = Join-Path $PSScriptRoot 'lint-brief.ps1'
if (Test-Path -LiteralPath $lintScript -PathType Leaf) {
    $previous = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $lintOut = @(& powershell -NoProfile -File $lintScript -Path $briefPath 2>&1 | ForEach-Object { "$_" })
    $lintCode = $LASTEXITCODE
    $ErrorActionPreference = $previous
    $reasons = @($lintOut | Where-Object { $_ -like '- *' })
    if ($lintCode -eq 0) { $lintLine = 'lint: BRIEF OK'; $lintOk = $true }
    elseif ($lintCode -eq 1 -and [regex]::IsMatch($brief, '\{\{[^}
]*\}\}')) { $lintLine = 'lint: TEMPLATE (fill placeholders, then lint-brief)' }   # expected: other sections are still blank too
    else {
        $detail = if ($reasons.Count -gt 0) { ($reasons -join '; ') } else { ($lintOut | Select-Object -First 1) }
        if ($detail.Length -gt 200) { $detail = $detail.Substring(0, 197) + '...' }
        $lintLine = "lint: FAIL $detail"
    }
}

$next = if ($lintOk) { "next: launch the agent in $worktree with $briefPath" }
else { "next: fill the placeholders in $briefPath, run scripts/lint-brief.ps1 -Path <brief> until BRIEF OK, then launch the agent in $worktree" }
Write-Output "branch: $branch"
Write-Output "worktree: $worktree"
Write-Output "brief: $briefPath"
Write-Output $lintLine
Write-Output $next
exit 0
