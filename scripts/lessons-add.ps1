<#
.SYNOPSIS
  Process v2: appends one lesson `- <date> | <area> | <cause> | <rule>` to docs/process/LEZIONI.md, without duplicates.
.DESCRIPTION
  A lesson is one cause -> rule pair learned from a red gate; scripts/make-brief.ps1 copies the lessons of the task's area
  into the brief's ErroriNoti field. A duplicate is the same area + cause + rule (case-insensitive, whitespace collapsed,
  any date): it is not added and `LESSON DUPLICATE` is printed. Fields are data: CR, LF, NUL, other control characters and
  the separator `|` are refused, each field is at most 300 characters, the area matches [A-Za-z0-9-]. The file must exist
  (fail closed: a wrong -Path never creates a new lessons file) and be under 1 MB; its BOM and line endings are kept, the
  write is atomic (temp file + replace).
  Every lesson also records a responsible owner and an expiry date, appended as optional trailing fields
  `| owner: <name> | scade: <yyyy-MM-dd>` (old 4-field lines stay valid; readers match only the leading fields).
  Without -Owner / -Expires the defaults are owner `unassigned` and date + 180 days, and `WARN` is printed.
  Exit 0 = `LESSON ADDED` or `LESSON DUPLICATE`, 2 = usage error or unreadable/oversize file.
.EXAMPLE
  powershell -NoProfile -File scripts/lessons-add.ps1 -Area script -Cause "-File does not split arrays" -Rule "split the string yourself"
#>
[CmdletBinding()]
param(
    [string]$Area,
    [string]$Cause,
    [string]$Rule,
    [string]$Path,
    [string]$Date,
    [string]$Owner,
    [string]$Expires,
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest
)
$ErrorActionPreference = 'Stop'
function Usage([string]$msg) { [Console]::Error.WriteLine("lessons-add: $msg"); exit 2 }

if ($Rest -and $Rest.Count -gt 0) { Usage "unknown argument: $($Rest[0])" }
if (-not $Path) { $Path = Join-Path (Split-Path -Parent $PSScriptRoot) 'docs/process/LEZIONI.md' }
if (-not $Date) { $Date = (Get-Date).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture) }
if ($Date -notmatch '^\d{4}-\d{2}-\d{2}$') { Usage 'invalid -Date (yyyy-MM-dd)' }
foreach ($pair in @(@('Area', $Area), @('Cause', $Cause), @('Rule', $Rule))) {
    $v = [string]$pair[1]
    if ($v.Trim() -eq '') { Usage "-$($pair[0]) is required" }
    if ($v.Length -gt 300) { Usage "-$($pair[0]) is longer than 300 characters" }
    if ($v -match '[\x00-\x1f\x7f\u0085  ]') { Usage "-$($pair[0]) contains a control character or line break" }
    if ($v.Contains('|')) { Usage "-$($pair[0]) contains the field separator '|'" }
}
$d0 = [datetime]::MinValue
if (-not [datetime]::TryParseExact($Date, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$d0)) { Usage 'invalid -Date (not a calendar date)' }
$warn = @()
if (-not $Owner -or $Owner.Trim() -eq '') { $Owner = 'unassigned'; $warn += '-Owner' }
if (-not $Expires -or $Expires.Trim() -eq '') {
    $Expires = $d0.AddDays(180).ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)
    $warn += '-Expires'
}
if ($Expires -notmatch '^\d{4}-\d{2}-\d{2}$') { Usage 'invalid -Expires (yyyy-MM-dd)' }
$exp = [datetime]::MinValue
if (-not [datetime]::TryParseExact($Expires, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref]$exp)) { Usage 'invalid -Expires (not a calendar date)' }
if ($exp -lt $d0) { Usage "-Expires $Expires is before -Date $Date" }
$v = [string]$Owner
if ($v.Length -gt 60) { Usage '-Owner is longer than 60 characters' }
if ($v -match '[\x00-\x1f\x7f\u0085\u2028\u2029]') { Usage '-Owner contains a control character or line break' }
if ($v.Contains('|')) { Usage "-Owner contains the field separator '|'" }
if ($v.Trim() -notmatch '^[A-Za-z0-9._@-]+( [A-Za-z0-9._@-]+)*$') { Usage 'invalid -Owner' }
$owner = ([regex]::Replace($Owner.Trim(), '\s+', ' '))
if ($Area.Trim() -notmatch '^[A-Za-z0-9-]{1,40}$') { Usage 'invalid -Area ([A-Za-z0-9-])' }
function Canon([string]$s) { ([regex]::Replace($s.Trim(), '\s+', ' ')) }
$area = (Canon $Area).ToLowerInvariant(); $cause = Canon $Cause; $rule = Canon $Rule

try { $full = [IO.Path]::GetFullPath($Path) } catch { Usage 'bad -Path' }
if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { Usage "lessons file not found: $full" }
if ((Get-Item -LiteralPath $full).Length -gt 1MB) { Usage "$full is over the 1 MB cap" }
try { $bytes = [IO.File]::ReadAllBytes($full) } catch { Usage "cannot read $full" }
if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { Usage "$full contains a NUL byte" }
$bom = ($bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF)
try { $text = (New-Object Text.UTF8Encoding($false, $true)).GetString($bytes) } catch { Usage "$full is not valid UTF-8" }
if ($text.Length -gt 0 -and $text[0] -eq [char]0xFEFF) { $text = $text.Substring(1) }
$nl = if ($text.Contains("`r`n")) { "`r`n" } else { "`n" }

$key = "$area|$($cause.ToLowerInvariant())|$($rule.ToLowerInvariant())"
foreach ($l in ($text -split "`r?`n")) {
    $m = [regex]::Match($l, '^- \d{4}-\d{2}-\d{2} \| (?<a>[^|]*) \| (?<c>[^|]*) \| (?<r>[^|]*)( \| owner: [^|]* \| scade: \d{4}-\d{2}-\d{2})?$')
    if (-not $m.Success) { continue }
    $k = "$((Canon $m.Groups['a'].Value).ToLowerInvariant())|$((Canon $m.Groups['c'].Value).ToLowerInvariant())|$((Canon $m.Groups['r'].Value).ToLowerInvariant())"
    if ($k -eq $key) { Write-Output "LESSON DUPLICATE (already in $full)"; exit 0 }
}

if ($text.Length -gt 0 -and -not $text.EndsWith("`n")) { $text += $nl }
$line = "- $Date | $area | $cause | $rule | owner: $owner | scade: $Expires"
$text += "$line$nl"
$tmpFile = "$full.tmp-" + [guid]::NewGuid().ToString('N').Substring(0, 8)
[IO.File]::WriteAllText($tmpFile, $text, (New-Object Text.UTF8Encoding($bom)))
try { [IO.File]::Replace($tmpFile, $full, [NullString]::Value) }
catch { Remove-Item -LiteralPath $tmpFile -Force -ErrorAction SilentlyContinue; Usage "cannot write $full : $($_.Exception.Message)" }
Write-Output "LESSON ADDED: $line"
if ($warn.Count -gt 0) { Write-Output "WARN: lesson has no $($warn -join ' and ') - defaults used (owner unassigned, expiry +180 days); pass them explicitly" }
exit 0
