<#
.SYNOPSIS
  Read-only integration plan for delivered task branches (CHAINMAP1). Run inside the repository.
.DESCRIPTION
  For each branch in -Branches (full ref names, e.g. origin/task/X; comma or space separated):
  - dependency chains by git ancestry: B depends on A when A is an ancestor of B (`git merge-base --is-ancestor`);
    two branches on the same commit: the one later by ordinal name depends on the other;
  - integration order: topological (dependency first), chain by chain; independent branches are separate chains;
  - diff lines (added + deleted, `git diff --numstat base...head`) against the nearest dependency, or -Main for the
    first of a chain; OVER_CAP above the cap read from `<Main>:docs/process/PROCESSO.md` (`Tetto di diff: <n> righe`; missing = ERROR
    `diff cap not found`, exit 2), `docs/process/riuso/` paths not counted;
  - READY when the NEWEST (last write time) review file <ReviewsDir>/<ID>/review-<ID>-*.md (not the pack
    review-<ID>.md, not *.prompt.md) has exactly one `Head: <sha>` line with the full sha (40 or 64 hex, as gate.py;
    a prefix is head_mismatch) equal to the branch head and exactly one verdict line, `Verdict: APPROVE`. Otherwise NEEDS-REVIEW reason=no_file |
    head_mismatch | verdict_not_approve | bad_file (unreadable, over 256 KB or NUL).
  Output: one `BRANCH <ref> chain=<n> pos=<k> base=<ref> head=<sha7> diff=<n> [OVER_CAP ]READY|NEEDS-REVIEW reason=<r>`
  line per branch in integration order, then `ORDER <ref> ...`.
  Never checks out, merges, fetches or writes anything.
  Exit: 0 plan computed (whatever the readiness); 2 usage error, unreadable -ReviewsDir or a ref that does not resolve
  (fail closed: no plan is printed).
#>
param(
    [string[]]$Branches = @(),
    [string]$ReviewsDir = '',
    [string]$Main = 'origin/main'
)
$ErrorActionPreference = 'Stop'
$MaxReviewBytes = 256KB

function Fail([string]$msg) { Write-Output "ERROR $msg"; exit 2 }
function RunGit([string[]]$a) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { $o = @(& git @a 2>$null | ForEach-Object { "$_" }) } finally { $ErrorActionPreference = $p }
    return [pscustomobject]@{ Code = $LASTEXITCODE; Lines = $o }
}
function Resolve([string]$ref) {
    if ($ref -eq '' -or $ref.StartsWith('-') -or $ref -match '[\s\x00-\x1f]') { Fail "invalid ref name: $ref" }
    $r = RunGit @('rev-parse', '--verify', '--quiet', "$ref^{commit}")
    if ($r.Code -ne 0 -or $r.Lines.Count -ne 1 -or $r.Lines[0] -notmatch '^[0-9a-f]{40}([0-9a-f]{24})?$') { Fail "ref does not resolve: $ref" }
    return $r.Lines[0]
}
function IsAncestor([string]$x, [string]$y) {
    $r = RunGit @('merge-base', '--is-ancestor', $x, $y)
    if ($r.Code -eq 0) { return $true }
    if ($r.Code -eq 1) { return $false }
    Fail "git merge-base failed for $x $y"
}
function DiffLines([string]$base, [string]$head) {
    $r = RunGit @('diff', '--numstat', '--no-renames', '--no-ext-diff', '--no-textconv', "$base...$head")
    if ($r.Code -ne 0) { Fail "git diff failed for $base...$head" }
    $n = 0
    foreach ($l in $r.Lines) {
        # docs/process/riuso/ is excluded from the cap count (PROCESSO.md section 3), as in prepr.ps1.
        if ($l -match '^(\d+)\t(\d+)\t(.*)$' -and -not $Matches[3].StartsWith('docs/process/riuso/')) { $n += [int]$Matches[1] + [int]$Matches[2] }
    }
    return $n
}
function ReviewState([string]$id, [string]$sha) {
    $dir = Join-Path $ReviewsDir $id
    if (-not (Test-Path -LiteralPath $dir -PathType Container)) { return 'no_file' }
    try {
        $files = @(Get-ChildItem -LiteralPath $dir -File -Filter ("review-{0}-*.md" -f $id) |
            Where-Object { $_.Name -notlike '*.prompt.md' } | Sort-Object -Property @{ Expression = 'LastWriteTimeUtc'; Descending = $true }, Name)
    }
    catch { return 'bad_file' }
    if ($files.Count -eq 0) { return 'no_file' }
    $f = $files[0]
    if ($f.Length -gt $MaxReviewBytes) { return 'bad_file' }
    try { $text = [IO.File]::ReadAllText($f.FullName, [Text.Encoding]::UTF8) } catch { return 'bad_file' }
    if ($text.IndexOf([char]0) -ge 0) { return 'bad_file' }
    # Same line framing as gate.py (Python splitlines): a lone CR, VT, FF, FS-RS, NEL, LS or PS also ends a line.
    $lines = $text.TrimStart([char]0xFEFF) -split '\r\n|[\n\r\x0b\x0c\x1c-\x1e\x85\u2028\u2029]'
    $heads = @($lines | Where-Object { $_ -match '^\W*head\s*:' })
    # Same rule as gate.py HEAD_RE: the full sha only (40 or 64 hex), equal to the branch head; a prefix never matches.
    if ($heads.Count -ne 1 -or $heads[0] -cnotmatch '^Head: ([0-9a-f]{40}|[0-9a-f]{64})\s*$' -or $Matches[1] -cne $sha) { return 'head_mismatch' }
    $verdicts = @($lines | Where-Object { $_ -match '^\W*verdict\b' })
    if ($verdicts.Count -ne 1 -or $verdicts[0] -cnotmatch '^Verdict: APPROVE\s*$') { return 'verdict_not_approve' }
    return 'READY'
}

$names = New-Object System.Collections.Generic.List[string]
foreach ($b in $Branches) {
    foreach ($part in ($b -split '[,\s]+')) {
        if ($part -ne '' -and -not $names.Contains($part)) { $names.Add($part) }
    }
}
if ($names.Count -eq 0) { Fail 'usage: integration-plan.ps1 -Branches origin/task/A,origin/task/B -ReviewsDir <dir> [-Main origin/main]' }
if ($ReviewsDir -eq '' -or -not (Test-Path -LiteralPath $ReviewsDir -PathType Container)) { Fail "-ReviewsDir is not a readable directory: $ReviewsDir" }
$inside = RunGit @('rev-parse', '--is-inside-work-tree')
if ($inside.Code -ne 0) { Fail 'not inside a git repository' }

$mainSha = Resolve $Main
# Diff cap: read from the main ref (never from a branch), single source PROCESSO.md section 3, same regex as prepr.ps1.
$capShow = RunGit @('show', ($mainSha + ':docs/process/PROCESSO.md'))
$Cap = 0
if ($capShow.Code -eq 0 -and (($capShow.Lines -join "`n") -match 'Tetto di diff: (\d+) righe')) { $Cap = [int]$Matches[1] }
if ($Cap -le 0) { Fail 'diff cap not found' }
$items = @()
foreach ($n in $names) {
    if ($n -cnotmatch '(^|/)task/([A-Za-z0-9][A-Za-z0-9._-]*)$' -or $Matches[2].Contains('..')) { Fail "not a task branch: $n" }
    $items += [pscustomobject]@{ Name = $n; Id = $Matches[2]; Sha = (Resolve $n); Anc = @(); Count = 0; Base = $Main; Chain = 0 }
}

# Strict partial order: x before y when x is an ancestor of y (same commit: ordinal name breaks the tie).
foreach ($y in $items) {
    foreach ($x in $items) {
        if ($x.Name -ceq $y.Name) { continue }
        $before = $false
        if ($x.Sha -eq $y.Sha) { $before = ([string]::CompareOrdinal($x.Name, $y.Name) -lt 0) }
        elseif (IsAncestor $x.Sha $y.Sha) { $before = $true }
        if ($before) { $y.Anc += $x }
    }
    $y.Count = $y.Anc.Count
}
$sorted = @($items | Sort-Object -Property Count, @{ Expression = { $_.Name }; Ascending = $true })
# Chains: connected components of the dependency edges; nearest dependency = the ancestor with the most ancestors.
$next = 0
foreach ($y in $sorted) {
    if ($y.Anc.Count -eq 0) { $next++; $y.Chain = $next; continue }
    $near = @($y.Anc | Sort-Object -Property @{ Expression = 'Count'; Descending = $true }, Name)[0]
    $y.Base = $near.Name
    $ids = @($y.Anc | ForEach-Object { $_.Chain } | Sort-Object -Unique)
    $y.Chain = $ids[0]
    if ($ids.Count -gt 1) { foreach ($z in $items) { if ($ids -contains $z.Chain) { $z.Chain = $ids[0] } } }
}
# Renumber chains 1..n in order of first appearance, then emit chain by chain.
$map = @{}; $k = 0
foreach ($y in $sorted) { if (-not $map.ContainsKey($y.Chain)) { $k++; $map[$y.Chain] = $k } }
$order = @(); $out = @()
for ($c = 1; $c -le $k; $c++) {
    $pos = 0
    foreach ($y in $sorted) {
        if ($map[$y.Chain] -ne $c) { continue }
        $pos++
        $baseRef = $mainSha; if ($y.Base -ne $Main) { $baseRef = ($items | Where-Object { $_.Name -ceq $y.Base })[0].Sha }
        $diff = DiffLines $baseRef $y.Sha
        $capTag = ''; if ($diff -gt $Cap) { $capTag = 'OVER_CAP ' }
        $state = ReviewState $y.Id $y.Sha
        $ready = 'READY'; if ($state -ne 'READY') { $ready = "NEEDS-REVIEW reason=$state" }
        $out += ("BRANCH {0} chain={1} pos={2} base={3} head={4} diff={5} {6}{7}" -f $y.Name, $c, $pos, $y.Base, $y.Sha.Substring(0, 7), $diff, $capTag, $ready)
        $order += $y.Name
    }
}
# Printed only once every line is computed: a late git failure (exit 2) leaves no partial plan.
$out | ForEach-Object { Write-Output $_ }
Write-Output ("ORDER {0}" -f ($order -join ' '))
exit 0
