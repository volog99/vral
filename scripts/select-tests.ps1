<#
.SYNOPSIS
  Maps changed files to a dotnet test filter for `verify.ps1 -Stage fast -Changed` (iteration only, never a merge gate).

.DESCRIPTION
  Prints exactly one line:
    NONE <reason>        nothing that can affect the tests changed (docs, scripts, .claude, android)
    FILTER <expression>  vstest filter (FullyQualifiedName~A|FullyQualifiedName~B) of the test classes that mention a changed type
    FULL <reason>        cannot map safely: run the whole fast tier

  Mapping is by type name: the types declared in each changed .cs file (src or tests) are searched, as whole words, in every
  test file; when no test mentions them, one more hop adds src files that mention a changed type and searches their types too. Test classes declared in
  a matching (or changed) test file are selected. Anything that is not a plain .cs file under src/ or tests/ (csproj, props,
  sln, json, resources, tool manifests, unknown paths) and any selection above -MaxClasses falls back to FULL: fail-open on
  the side of running more tests, never fewer. The textual mapping misses indirect users (reflection, config strings), so a
  green selection is NOT a merge proof; the full gate still runs.
#>
param(
    [Parameter(Mandatory)][string[]]$Changed,
    [string]$Root,
    [int]$MaxClasses = 60
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path $PSScriptRoot -Parent }

$ignored = '^(docs/|scripts/|\.claude/|android/|deploy/|sandbox-images/|\.github/|[^/]+\.md$|\.gitignore$|\.gitattributes$|Avvia-Assistant\.cmd$)'
$typeDecl = [regex]'(?m)^\s*(?:(?:public|internal|private|protected|sealed|static|abstract|partial|readonly|file|unsafe)\s+)*(?:class|record(?:\s+(?:class|struct))?|struct|interface|enum)\s+([A-Za-z_]\w*)'

function Get-DeclaredTypes([string]$path) {
    $text = [IO.File]::ReadAllText($path)
    return @($typeDecl.Matches($text) | ForEach-Object { $_.Groups[1].Value } | Sort-Object -Unique)
}

$paths = @($Changed | ForEach-Object { "$_".Trim().Replace('\', '/') } | Where-Object { $_ })
$relevant = @($paths | Where-Object { $_ -notmatch $ignored })
if ($relevant.Count -eq 0) { Write-Output "NONE $($paths.Count) changed files, none under src/ or tests/"; exit 0 }

foreach ($p in $relevant) {
    if ($p -notmatch '^(src|tests)/.+\.cs$' -or $p -match '/(bin|obj)/' -or $p -match '(^|/)\.\.?(/|$)') { Write-Output "FULL unmapped change: $p"; exit 0 }
}

$srcFiles = @(Get-ChildItem -Path (Join-Path $Root 'src') -Recurse -Filter '*.cs' -File -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
$testDir = Join-Path $Root 'tests/Ryzhuk.Assistant.Tests'
$testFiles = @(Get-ChildItem -Path $testDir -Recurse -Filter '*.cs' -File -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' })
if ($testFiles.Count -eq 0) { Write-Output 'FULL no test files found'; exit 0 }

$testTexts = @{}
foreach ($f in $testFiles) { $testTexts[$f.FullName] = [IO.File]::ReadAllText($f.FullName) }

$types = [System.Collections.Generic.HashSet[string]]::new()
$selectedFiles = [System.Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($p in $relevant) {
    $full = Join-Path $Root $p
    if (-not (Test-Path $full)) { continue }   # deleted file: its dependants are found through the other changed files
    foreach ($t in Get-DeclaredTypes $full) { [void]$types.Add($t) }
    if ($p -like 'tests/Ryzhuk.Assistant.Tests/*') { [void]$selectedFiles.Add($full) }
    elseif ($p -like 'tests/*') { Write-Output "FULL change outside the test project: $p"; exit 0 }
}

function Find-Mentions([System.Collections.Generic.HashSet[string]]$names, $files, $texts) {
    if ($names.Count -eq 0) { return @() }
    $rx = [regex]::new('\b(?:' + (($names | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\b')
    return @($files | Where-Object { $rx.IsMatch($(if ($texts) { $texts[$_.FullName] } else { [IO.File]::ReadAllText($_.FullName) })) })
}

# Hop 1: test files that mention a changed type.
foreach ($f in Find-Mentions $types $testFiles $testTexts) { [void]$selectedFiles.Add($f.FullName) }

# Hop 2, only when no test mentions the changed types directly: src files that mention a changed type contribute their
# own types (a widely used type would otherwise select most of the suite through its users).
if ($selectedFiles.Count -eq 0) {
    $hop = [System.Collections.Generic.HashSet[string]]::new()
    foreach ($f in Find-Mentions $types $srcFiles $null) { foreach ($t in Get-DeclaredTypes $f.FullName) { if (-not $types.Contains($t)) { [void]$hop.Add($t) } } }
    foreach ($f in Find-Mentions $hop $testFiles $testTexts) { [void]$selectedFiles.Add($f.FullName) }
}

$classes = [System.Collections.Generic.HashSet[string]]::new()
foreach ($file in $selectedFiles) {
    if (-not $testTexts.ContainsKey($file)) { continue }
    foreach ($m in $typeDecl.Matches($testTexts[$file])) { [void]$classes.Add($m.Groups[1].Value) }
}

if ($classes.Count -eq 0) { Write-Output 'FULL no test class mentions the changed types'; exit 0 }
if ($classes.Count -gt $MaxClasses) { Write-Output "FULL selection too wide ($($classes.Count) test classes > $MaxClasses)"; exit 0 }
Write-Output ('FILTER ' + ((@($classes | Sort-Object) | ForEach-Object { "FullyQualifiedName~.$_" }) -join '|'))
exit 0
