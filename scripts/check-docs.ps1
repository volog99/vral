<#
.SYNOPSIS
  Documentation hygiene gate: every *.md / *.json under the repo root, docs/ and .claude/
  must be valid UTF-8, and docs/ROADMAP.json must parse as JSON.
  Excludes docs/sources, bin, obj, .claude/worktrees. Exit 1 with one line per problem.
  -Generated : (default since process v2 stage 8; -NoGenerated turns it off) also run `python -I scripts/rz docs --check` (process v2): a manual edit inside the generated blocks of
  NEXT.md, docs/PROJECT_STATUS.md or docs/AI-HANDOFF.md is a problem. Python missing = problem (fail closed).
  Links and index (DOCLINT1, TRIAL mode): also runs `rz docs --links` (broken markdown links and backticked repo paths) and
  `rz docs --index` (docs/ entries missing from docs/DOCUMENTATION_INDEX.md). Problems are printed as `WARN LINKS: ...`
  (first 10 lines, then a count) and do NOT change the exit code, unless -StrictLinks is passed: then every problem line is
  a `LINKS: ...` problem and the exit code is 1. Making -StrictLinks the default (blocking) is an OWNER decision, not taken yet.
#>
param([switch]$Generated, [switch]$NoGenerated, [switch]$StrictLinks)
if (-not $NoGenerated) { $Generated = [switch]::new($true) }
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$strict = New-Object System.Text.UTF8Encoding($false, $true)
$problems = @()
$count = 0
$skip = '/(docs/sources|bin|obj|node_modules|\.git|\.claude/worktrees)/'
$files = @()
$files += Get-ChildItem -LiteralPath $root -File -ErrorAction SilentlyContinue | Where-Object { $_.Extension -in '.md', '.json' }
foreach ($d in 'docs', '.claude') {
    $p = Join-Path $root $d
    if (Test-Path -LiteralPath $p) {
        $files += Get-ChildItem -LiteralPath $p -Recurse -File | Where-Object { $_.Extension -in '.md', '.json' }
    }
}
foreach ($f in $files) {
    $rel = $f.FullName.Substring($root.Length).Replace('\', '/').TrimStart('/')
    if (('/' + $rel) -match $skip) { continue }
    $count++
    try { [void]$strict.GetString([IO.File]::ReadAllBytes($f.FullName)) }
    catch { $problems += "INVALID UTF-8: $rel" }
}
$road = Join-Path $root 'docs/ROADMAP.json'
try { [void]([IO.File]::ReadAllText($road, [Text.Encoding]::UTF8) | ConvertFrom-Json) }
catch { $problems += 'INVALID JSON: docs/ROADMAP.json' }
if ($Generated) {
    $py = Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $py) { $problems += 'GENERATED: python not found (needed by rz docs --check)' }
    else {
        $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
        $out = @(& $py.Source '-I' (Join-Path $root 'scripts/rz') 'docs' '--check' '--repo' $root)
        $code = $LASTEXITCODE
        $ErrorActionPreference = $old
        if ($code -ne 0) {
            # always one problem line: a child that dies with no stdout (Store stub 9009, traceback) never yields DOCS PASS
            $problems += "GENERATED: rz docs --check exited $code"
            $problems += @($out | Where-Object { $_ -and $_ -notmatch '^GENERATED SKIP' } | ForEach-Object { "GENERATED: $_" })
        }
    }
}
$py = Get-Command python -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $py) { $py = Get-Command python3 -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1 }
$linkLines = @()
if (-not $py) { $linkLines += 'python not found (needed by rz docs --links)' }
else {
    $old = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    foreach ($flag in '--links', '--index') {
        $out = @(& $py.Source '-I' (Join-Path $root 'scripts/rz') 'docs' $flag '--repo' $root)
        $code = $LASTEXITCODE
        if ($code -ne 0) {
            $linkLines += @($out | Where-Object { $_ -match '^(LINK |UNINDEXED )' } | ForEach-Object { "$_" })
            if (-not ($out | Where-Object { $_ -match '^(LINK |UNINDEXED )' })) { $linkLines += "rz docs $flag exited $code" }
        }
    }
    $ErrorActionPreference = $old
}
if ($StrictLinks) { $problems += @($linkLines | ForEach-Object { "LINKS: $_" }) }
elseif ($linkLines.Count) {
    $linkLines | Select-Object -First 10 | ForEach-Object { Write-Output "WARN LINKS: $_" }
    if ($linkLines.Count -gt 10) { Write-Output ("WARN LINKS: ... and {0} more (python -I scripts/rz docs --links)" -f ($linkLines.Count - 10)) }
}
if ($problems.Count) { $problems | ForEach-Object { Write-Output $_ }; exit 1 }
Write-Output "DOCS PASS ($count files)"
exit 0
