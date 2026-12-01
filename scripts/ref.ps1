<#
.SYNOPSIS
  Exact symbol lookup from the Roslyn code index (.index/symbols.tsv).
.DESCRIPTION
  Prints matching rows as `file:start-end  kind  container.name  signature` (max 20 rows).
  Regenerates the index first (scripts/code-index.cs) when it is missing, older than any
  src/tests *.cs file, or when the number of indexed files differs from the files on disk.
  Read the result with offset=start and limit=end-start+1.
.EXAMPLE
  powershell -NoProfile -File scripts/ref.ps1 MissionRunner
  powershell -NoProfile -File scripts/ref.ps1 PolicyStore.Save -Kind method
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)][string]$Name,
    [string]$Kind
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$symbols = Join-Path $root '.index/symbols.tsv'
$filesIndex = Join-Path $root '.index/files.tsv'

function Get-SourceFiles {
    foreach ($top in 'src', 'tests') {
        $dir = Join-Path $root $top
        if (Test-Path -LiteralPath $dir) {
            Get-ChildItem -LiteralPath $dir -Recurse -File -Filter '*.cs' |
                Where-Object { $_.FullName.Substring($root.Length) -notmatch '[\\/](bin|obj)[\\/]' }
        }
    }
}

$sources = @(Get-SourceFiles)
$stale = -not (Test-Path -LiteralPath $symbols) -or -not (Test-Path -LiteralPath $filesIndex)
if (-not $stale) {
    $indexTime = (Get-Item -LiteralPath $symbols).LastWriteTimeUtc
    $newest = ($sources | Measure-Object -Property LastWriteTimeUtc -Maximum).Maximum
    $indexedFiles = @(Get-Content -LiteralPath $filesIndex).Count - 1
    $stale = ($null -ne $newest -and $newest -gt $indexTime) -or ($indexedFiles -ne $sources.Count)
}

if ($stale) {
    Push-Location $root
    try {
        $out = & dotnet run scripts/code-index.cs 2>&1
        if ($LASTEXITCODE -ne 0) {
            $out | Select-Object -Last 20 | ForEach-Object { [Console]::Error.WriteLine($_) }
            throw 'code-index failed'
        }
        [Console]::Error.WriteLine(($out | Select-Object -Last 1))
    }
    finally {
        Pop-Location
    }
}

# "Name" matches the symbol name; "Container.Name" matches the end of "<container>.<name>" on segment boundaries.
$needle = $Name.Trim()
$rows = foreach ($line in [System.IO.File]::ReadLines($symbols) | Select-Object -Skip 1) {
    $f = $line.Split("`t")
    if ($f.Count -lt 7) { continue }
    if ($Kind -and $f[0] -ne $Kind) { continue }
    $qualified = if ($f[2]) { $f[2] + '.' + $f[1] } else { $f[1] }
    $hit = if ($needle.Contains('.')) {
        $qualified.Equals($needle, 'OrdinalIgnoreCase') -or $qualified.EndsWith('.' + $needle, 'OrdinalIgnoreCase')
    }
    else {
        $f[1].Equals($needle, 'OrdinalIgnoreCase')
    }
    if ($hit) {
        '{0}:{1}-{2}  {3}  {4}  {5}' -f $f[3], $f[4], $f[5], $f[0], $qualified, $f[6]
    }
}

$rows = @($rows)
if ($rows.Count -eq 0) {
    [Console]::Error.WriteLine("ref: no symbol matches '$Name'" + $(if ($Kind) { " (kind=$Kind)" } else { '' }) + '; use Grep for non-symbol text.')
    exit 1
}

$rows | Select-Object -First 20
if ($rows.Count -gt 20) {
    [Console]::Error.WriteLine("ref: $($rows.Count - 20) more matches not shown; qualify the name (Container.Name) or add -Kind.")
}
