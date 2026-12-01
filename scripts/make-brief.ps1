<#
.SYNOPSIS
  Process v2: builds a subagent brief in one step (no AI): the fixed head docs/process/briefs/TESTA.txt first and byte-identical
  (prompt cache), then the task part from a docs/process/briefs template with the eight fields Obiettivo, File, Criteri,
  ErroriNoti, Tetti, Stop, Verifica, Tipo; then runs scripts/lint-brief.ps1.
.DESCRIPTION
  Fills {{ID}}, {{absolute path}} (-Worktree), {{OBIETTIVO}} (-Goal), {{CRITERI}} (-Criteria, ';'-separated, numbered),
  {{FILE}} (-Items through scripts/context-pack.ps1: `path:start-end` lines from scripts/ref.ps1), {{ERRORI}} (the lines of
  docs/process/LEZIONI.md whose area equals -Area; default from the type: panel-ui pannello, script script, hook-security
  sicurezza, else backend) and the Tipo line (-Tipo normale|src|sicurezza,
  default the template's). Values are data: CR/LF in -Goal/-Criteria become spaces, so they cannot add or override a field.
  Placeholders left unfilled stay as {{...}} for the coordinator (lint then prints BRIEF FAIL, expected until filled).
  -Out defaults to %TEMP%\ryzhuk-briefs\<Task>.md. Exit 0 = brief written (lint verdict printed), 2 = usage error (bad id,
  type, area or Tipo, missing template or head, output exists without -Force).
.EXAMPLE
  powershell -NoProfile -File scripts/make-brief.ps1 -Task PV2X -Type script -Area script -Goal "..." -Criteria "Given a, then b;Given c, then d" -Items "scripts/close-task.ps1:1-40" -Worktree C:\w\pv2x
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)][Alias('Id')][string]$Task,
    [string]$Type = 'feature',
    [string]$Area,
    [string]$Tipo,
    [string]$Goal,
    [string]$Criteria,
    [string]$Worktree,
    [string[]]$Items = @(),
    [string]$Out,
    [string]$Root,
    [switch]$Force
)
$ErrorActionPreference = 'Stop'
function Usage([string]$msg) { [Console]::Error.WriteLine("make-brief: $msg"); exit 2 }
function OneLine([string]$s) { ([regex]::Replace([string]$s, '[\x00-\x1f\x7f]+', ' ')).Trim() }

$Items = @($Items | ForEach-Object { $_ -split ';' } | Where-Object { $_ })  # -File does not split arrays: items separated by ';'
if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
if ($Task -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$') { Usage 'invalid task id' }
if ($Type -notmatch '^[A-Za-z0-9-]{1,40}$') { Usage 'invalid type' }
if (-not $Area) {
    # default area (spec section 5: backend, pannello, script, doc, sicurezza) from the template type
    $Area = switch ($Type) { 'panel-ui' { 'pannello' } 'script' { 'script' } 'hook-security' { 'sicurezza' } default { 'backend' } }
}
if ($Area -notmatch '^[A-Za-z0-9-]{1,40}$') { Usage 'invalid area' }
if ($Tipo -and $Tipo -cnotmatch '^(normale|src|sicurezza)$') { Usage 'invalid -Tipo (normale|src|sicurezza)' }
$tpl = Join-Path $Root "docs/process/briefs/$Type.md"
$headPath = Join-Path $Root 'docs/process/briefs/TESTA.txt'
if (-not (Test-Path -LiteralPath $tpl -PathType Leaf)) { Usage "no template $Type" }
if (-not (Test-Path -LiteralPath $headPath -PathType Leaf)) { Usage 'fixed head docs/process/briefs/TESTA.txt not found' }
if (-not $Out) { $Out = Join-Path ([IO.Path]::GetTempPath()) "ryzhuk-briefs\$Task.md" }
$Out = [IO.Path]::GetFullPath($Out)
if ((Test-Path -LiteralPath $Out) -and -not $Force) { Usage "$Out exists (use -Force)" }

$utf8 = New-Object Text.UTF8Encoding($false)
$head = [IO.File]::ReadAllText($headPath, $utf8)   # verbatim: the head is never edited per task
$text = [IO.File]::ReadAllText($tpl, $utf8)
$text = $text -replace '(?s)<!--.*?-->\s*', ''
$text = $text.Replace('{{ID}}', $Task)
if ($Worktree) { $text = $text.Replace('{{absolute path}}', (OneLine $Worktree)) }
if ($Goal) { $g = OneLine $Goal; $text = [regex]::Replace($text, '\{\{OBIETTIVO\}\}', { param($m) $g }) }
if ($Criteria) {
    $i = 0
    $crit = (@($Criteria -split ';' | ForEach-Object { OneLine $_ } | Where-Object { $_ }) | ForEach-Object { $i++; "$i. $_" }) -join "`n"
    if ($crit) { $text = [regex]::Replace($text, '\{\{CRITERI\}\}', { param($m) $crit }) }
}
if ($Items.Count -gt 0) {
    $refs = @(& powershell -NoProfile -File (Join-Path $PSScriptRoot 'context-pack.ps1') -Root $Root @Items) | Where-Object { "$_" -match '^\s*-\s' }
    $refBlock = ($refs | ForEach-Object { "$_".TrimEnd() }) -join "`n"
    if ($refBlock) { $text = [regex]::Replace($text, '\{\{FILE\}\}', { param($m) $refBlock }) }
}
# ErroriNoti: lessons of the area, `- <date> | <area> | <cause> | <rule>` (docs/process/LEZIONI.md, written by scripts/lessons-add.ps1)
$lessons = @()
$lz = Join-Path $Root 'docs/process/LEZIONI.md'
if (Test-Path -LiteralPath $lz -PathType Leaf) {
    foreach ($l in [IO.File]::ReadAllLines($lz, $utf8)) {
        $m = [regex]::Match($l, '^- \d{4}-\d{2}-\d{2} \| (?<a>[^|]+?) \| ')
        if ($m.Success -and $m.Groups['a'].Value.Trim().Equals($Area, [StringComparison]::OrdinalIgnoreCase)) { $lessons += $l.TrimEnd() }
    }
}
$err = if ($lessons.Count -gt 0) { $lessons -join "`n" } else { "- nessuna lezione registrata per l'area $Area" }
$text = [regex]::Replace($text, '\{\{ERRORI\}\}', { param($m) $err })
if ($Tipo) { $text = [regex]::Replace($text, '(?m)^Tipo:[^\r\n]*', "Tipo: $Tipo") }

$dir = Split-Path -Parent $Out
if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
[IO.File]::WriteAllText($Out, $head + $text, $utf8)
$left = ([regex]::Matches($text, '\{\{[^}\r\n]*\}\}')).Count
Write-Output "make-brief: wrote $Out ($left placeholder(s) left for the coordinator)"
& powershell -NoProfile -File (Join-Path $PSScriptRoot 'lint-brief.ps1') -Path $Out
exit 0
