<#
.SYNOPSIS
  Builds the `Refs:` block of a brief: exact `file:start-end` ranges for symbols (via scripts/ref.ps1) and paths.
.DESCRIPTION
  Each item is a C# symbol (`MissionRunner`, `PolicyStore.Save`), a repo-relative path (`src/x/Foo.cs`, whole file when
  it has at most 300 lines, otherwise flagged: locate the lines first) or a path with a range (`src/x/Foo.cs:40-90`,
  end clamped to the file length). The agent then Reads with offset=start and limit=end-start+1.
  Items are data, never code: symbols go to ref.ps1 as a single argument and must look like identifiers; paths must
  stay inside the repo root (only line counts are read, file content is never printed).
  Exit 0 = every item resolved, 1 = at least one UNRESOLVED/REJECTED item (still listed), 2 = usage error.
.EXAMPLE
  powershell -NoProfile -File scripts/context-pack.ps1 MissionRunner PolicyStore.Save src/Ryzhuk.Assistant.Core/Foo.cs:10-80
#>
[CmdletBinding()]
param(
    [string]$Root,
    [Parameter(ValueFromRemainingArguments = $true, Position = 0)][string[]]$Items
)

$ErrorActionPreference = 'Stop'
# Defaults are set here, not in the param block: $PSScriptRoot is not reliable in param defaults on Windows PowerShell 5.1.
if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
# HARDEN1: the symbol resolver is ALWAYS the ref.ps1 next to this script. There is no parameter to name another script (it was
# arbitrary code execution for anyone who could pass arguments); a test that needs a fake resolver copies this script and a
# fake ref.ps1 into a throwaway scripts\ directory instead (see scripts/tests/process-selftest.ps1).
$RefScript = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'ref.ps1'))
$items = @($Items | ForEach-Object { if ($_) { $_.Trim() } } | Where-Object { $_ } | Select-Object -Unique)
# An item that looks like an option (e.g. the removed -RefScript) is a usage error, never data: nothing is run.
foreach ($it in $items) {
    if ($it.StartsWith('-')) {
        [Console]::Error.WriteLine("usage: unknown option or item starting with '-': $($it.Substring(0, [Math]::Min($it.Length, 40)))")
        exit 2
    }
}
if ($items.Count -eq 0) {
    [Console]::Error.WriteLine('usage: context-pack.ps1 [-Root dir] <symbol|path|path:start-end> ...')
    exit 2
}

$rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
$maxWhole = 300
$bad = 0
$badChars = [IO.Path]::GetInvalidPathChars() + [char[]]'*?<>|"'
$out = New-Object System.Collections.Generic.List[string]

function Rel([string]$full) { $full.Substring($rootFull.Length).TrimStart('\', '/').Replace('\', '/') }
function LineCount([string]$full) { $n = 0; foreach ($l in [IO.File]::ReadLines($full)) { $n++ }; $n }

foreach ($item in $items) {
    $range = $null
    $name = $item
    $m = [regex]::Match($item, '^(?<p>.+?):(?<s>\d+)-(?<e>\d+)$')
    if ($m.Success) { $name = $m.Groups['p'].Value; $range = @([int]$m.Groups['s'].Value, [int]$m.Groups['e'].Value) }

    # Characters that cannot be in a Windows path (or are wildcards/redirection) mean "not a path": the item is data.
    $pathLike = $false
    if ($name.IndexOfAny($badChars) -lt 0) {
        $pathLike = $name -match '[\\/]' -or [IO.Path]::IsPathRooted($name) -or (Test-Path -LiteralPath (Join-Path $rootFull $name) -PathType Leaf -ErrorAction SilentlyContinue)
    }
    if ($pathLike) {
        $full = try { [IO.Path]::GetFullPath($(if ([IO.Path]::IsPathRooted($name)) { $name } else { Join-Path $rootFull $name })) } catch { $null }
        if (-not $full -or -not $full.StartsWith($rootFull + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
            $out.Add("- REJECTED: $item is outside the repo root"); $bad++; continue
        }
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { $out.Add("- UNRESOLVED: $item (no such file)"); $bad++; continue }
        $total = LineCount $full
        $rel = Rel $full
        if ($range) {
            if ($range[0] -lt 1 -or $range[0] -gt $range[1] -or $range[0] -gt $total) {
                $out.Add("- UNRESOLVED: $item (range outside 1-$total)"); $bad++; continue
            }
            $out.Add(('- {0}:{1}-{2}' -f $rel, $range[0], [Math]::Min($range[1], $total)))
        }
        elseif ($total -le $maxWhole) { $out.Add(('- {0}:1-{1}' -f $rel, [Math]::Max($total, 1))) }
        else { $out.Add("- ${rel}  ($total lines: do not read whole; locate the lines with scripts/ref.ps1 or Grep -n, or give path:start-end)") }
        continue
    }

    if ($range -or $name -notmatch '^[\p{L}_][\p{L}\p{N}_.]*$') {
        $out.Add("- UNRESOLVED: $item (not an identifier or an existing path; use Grep -n)"); $bad++; continue
    }
    $prev = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $rows = @(& powershell -NoProfile -File $RefScript $name 2>$null | ForEach-Object { "$_" } | Where-Object { $_ -match '^\S+:\d+-\d+\s' })
    $code = $LASTEXITCODE
    $ErrorActionPreference = $prev
    if ($code -ne 0 -or $rows.Count -eq 0) { $out.Add("- UNRESOLVED: $item (no symbol match; use Grep -n)"); $bad++; continue }
    foreach ($r in $rows) { $out.Add("- $r") }
}

Write-Output 'Refs (Read with offset=start, limit=end-start+1):'
$out | ForEach-Object { Write-Output $_ }
if ($bad -gt 0) { exit 1 }
exit 0
