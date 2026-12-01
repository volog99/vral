<#
.SYNOPSIS
  Mechanical check of a subagent brief before launch (no AI): the eight process-v2 fields present, unique and filled.
.DESCRIPTION
  A brief is the fixed head (docs/process/briefs/TESTA.txt, written by scripts/make-brief.ps1) followed by the task part
  in the shape of docs/process/briefs/*.md. Field labels start a line, as `Label:` or `## Label`:
    Obiettivo  (not empty)            File      (at least one path, ideally `path:start-end` from scripts/ref.ps1)
    Criteri    (numbered 1. 2. ...)   ErroriNoti (lessons of the area from docs/process/LEZIONI.md, or "nessuna")
    Tetti      (reads and turns, with numbers: `letture N, turni N`)
    Stop       (not empty)            Verifica  (scripts/verify.ps1 or a scripts/tests self-test; never raw dotnet build/test)
    Tipo       (exactly one of normale | src | sicurezza)
  `BRIEF OK` only with all eight. A ninth label, Consumatori, is required only when Tipo is src or sicurezza (for every new type,
  route, table, flag or counter: who reads it and where; a TrustRouteTable row per new route; or "nessuno: <why>"): missing, empty or
  given twice fails. It is not one of the eight, and a Tipo normale brief may omit it. A field given twice fails (a later copy could silently override the first). No leftover
  `{{placeholder}}`. Every numbered criterion must name its proof (a backticked command or test name, or one of test, self-test,
  selftest, rosso, red, mutation, mutazione, prova, quote, cita): else `Criteri <n>: no proof named`. Every name after `Rule files:` must exist as .claude/rules/<name>.md (PROC6). A missing Worktree line
  is only a warning. Briefs over 1 MB are refused as unreadable.
  Exit 0 = `BRIEF OK`, 1 = `BRIEF FAIL` (reasons listed), 2 = usage error (file missing, unreadable or oversize).
.EXAMPLE
  powershell -NoProfile -File scripts/lint-brief.ps1 -Path C:\tmp\brief.md
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0)][string]$Path
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
    [Console]::Error.WriteLine("lint-brief: file not found: $Path")
    exit 2
}
try {
    if ((Get-Item -LiteralPath $Path).Length -gt 1MB) {
        [Console]::Error.WriteLine("lint-brief: $Path is over the 1 MB cap")
        exit 2
    }
    $text = (Get-Content -LiteralPath $Path -Raw -Encoding UTF8)
    if ($null -eq $text) { $text = '' }
    $text = $text.Replace([string][char]0, '')
}
catch {
    [Console]::Error.WriteLine("lint-brief: cannot read $Path : $($_.Exception.Message)")
    exit 2
}

$fields = @('Obiettivo', 'File', 'Criteri', 'ErroriNoti', 'Tetti', 'Stop', 'Verifica', 'Tipo')
$labels = ($fields + @('Consumatori', 'Task', 'Worktree', 'Agente')) -join '|'
# Label line: `Label:` / `**Label**:` / `## Label` (optionally `Label (note):`). `File` must not match `Files`.
$labelRx = "^\s*(?:#{1,6}\s*|\*\*)?(?<l>$labels)(?:\*\*)?\s*(?:\([^)\r\n]*\))?\s*(?::|$)"

# Section = text after the label on its line + following lines up to the next label line.
$sections = @{}
$counts = @{}
$current = $null
foreach ($line in ($text -split "`r?`n")) {
    $m = [regex]::Match($line, $labelRx, 'IgnoreCase')
    if ($m.Success) {
        $current = $m.Groups['l'].Value.ToLowerInvariant()
        if (-not $counts.ContainsKey($current)) { $counts[$current] = 0; $sections[$current] = New-Object System.Text.StringBuilder }
        $counts[$current]++
        [void]$sections[$current].AppendLine($line.Substring($m.Length))
        continue
    }
    if ($current) { [void]$sections[$current].AppendLine($line) }
}

$problems = New-Object System.Collections.Generic.List[string]
$warnings = New-Object System.Collections.Generic.List[string]
function Body([string]$name) { $k = $name.ToLowerInvariant(); if ($sections.ContainsKey($k)) { $sections[$k].ToString().Trim() } else { $null } }

foreach ($f in $fields) {
    $k = $f.ToLowerInvariant()
    if (-not $counts.ContainsKey($k)) { $problems.Add("missing $f field"); continue }
    if ($counts[$k] -gt 1) { $problems.Add("duplicate $f field ($($counts[$k]) times): give each field once") }
}

$v = Body 'Obiettivo'
if ($null -ne $v -and $v -eq '') { $problems.Add('Obiettivo is empty') }
$v = Body 'File'
if ($null -ne $v -and $v -notmatch '[\w.-]+[\\/][\w./\\-]+|\b[\w-]+\.(cs|ps1|md|json|js|py|toml|csproj|props|kt|html|txt)\b') { $problems.Add('File lists no path (use path:start-end from scripts/ref.ps1 or scripts/context-pack.ps1)') }
$v = Body 'Criteri'
if ($null -ne $v -and $v -notmatch '(?m)^\s*\d+[.)]\s+\S') { $problems.Add('Criteri has no numbered criteria (1. ... 2. ...)') }
$v = Body 'ErroriNoti'
if ($null -ne $v -and $v -eq '') { $problems.Add('ErroriNoti is empty (lessons of the area, or "nessuna")') }
$v = Body 'Tetti'
if ($null -ne $v -and ($v -notmatch '(?i)\b(letture|reads)\b\D{0,12}\d+' -or $v -notmatch '(?i)\b(turni|turns)\b\D{0,12}\d+')) { $problems.Add('Tetti must give numeric caps for reads and turns (letture N, turni N)') }
$v = Body 'Stop'
if ($null -ne $v -and $v -eq '') { $problems.Add('Stop is empty') }
$v = Body 'Verifica'
if ($null -ne $v) {
    if ($v -match '(?i)\bdotnet\s+(build|test)\b') { $problems.Add('Verifica must not use raw dotnet build/test (scripts/verify.ps1 only)') }
    elseif ($v -notmatch '(?i)verify\.ps1|scripts[\\/]tests[\\/][\w.-]+\.ps1|unittest') { $problems.Add('Verifica must name scripts/verify.ps1 or a scripts/tests self-test') }
}
$v = Body 'Tipo'
if ($null -ne $v -and (($v -split "`r?`n")[0].Trim()) -cnotmatch '^(normale|src|sicurezza)$') { $problems.Add('Tipo must be exactly one of normale | src | sicurezza') }
# PROC1127E: Consumatori is mandatory for Tipo src/sicurezza (a flag, route or table nobody reads); a duplicate fails for any Tipo
$tipoFirst = if ($null -ne $v) { ($v -split "`r?`n")[0].Trim() } else { '' }
if ($counts.ContainsKey('consumatori') -and $counts['consumatori'] -gt 1) { $problems.Add("duplicate Consumatori field ($($counts['consumatori']) times): give each field once") }
if ($tipoFirst -cmatch '^(src|sicurezza)$') {
    $cv = Body 'Consumatori'
    if ($null -eq $cv) { $problems.Add('missing Consumatori field (Tipo src/sicurezza: for every new type, route, table, flag or counter, who reads it and where; TrustRouteTable row per new route; or "nessuno: <why>")') }
    elseif ($cv -eq '') { $problems.Add('Consumatori is empty') }
}

# PROC6: every "Rule files: a, b" / "Rule files to read: a, b" names files that exist in .claude/rules (a dead reference is silent otherwise)
$rulesDir = Join-Path (Split-Path -Parent $PSScriptRoot) '.claude/rules'
foreach ($rm in [regex]::Matches($text, '(?im)\brule files(?:\s+to\s+read)?\s*:\s*(?<v>[^\r\n]*)')) {
    $rv = [regex]::Replace($rm.Groups['v'].Value, '\{\{[^}]*\}\}|\([^)]*\)', '')
    $rv = ($rv -split '(?:\.\s|\.$|;|\|)')[0]
    foreach ($tok in ($rv -split '\s*(?:,|\+|\band\b)\s*')) {
        $n = $tok.Trim().Trim('`') -replace '\.md$', ''
        if ($n -notmatch '^[A-Za-z0-9_-]+$') { if ($n -and $n -notmatch '\s') { $warnings.Add("Rule files: '$n' is not a plain rule name (use the .claude/rules file name without extension)") }; continue }
        if (-not (Test-Path -LiteralPath (Join-Path $rulesDir "$n.md") -PathType Leaf)) { $problems.Add("Rule files: '$n' does not exist in .claude/rules") }
    }
}

# Measurable success: a criterion nobody can check by running something is a wish (warning only, so existing briefs keep passing)
$v = Body 'Criteri'
if ($null -ne $v -and $v -match '(?m)^\s*\d+[.)]\s+\S') {
    # each numbered criterion (its line plus continuation lines up to the next number) must name its proof
    $critNo = $null; $critBuf = New-Object System.Text.StringBuilder; $crits = New-Object System.Collections.Generic.List[object]
    foreach ($cl in ($v -split "`r?`n")) {
        $cm = [regex]::Match($cl, '^\s*(?<n>\d+)[.)](?:[ \t]|$)')
        if ($cm.Success) {
            if ($null -ne $critNo) { $crits.Add(@($critNo, $critBuf.ToString())) }
            $critNo = $cm.Groups['n'].Value; $critBuf = New-Object System.Text.StringBuilder
        }
        if ($null -ne $critNo) { [void]$critBuf.AppendLine($cl) }
    }
    if ($null -ne $critNo) { $crits.Add(@($critNo, $critBuf.ToString())) }
    foreach ($c in $crits) {
        if ($c[1] -notmatch '`[^`\r\n]+`|(?i)\b(test|self-test|selftest|rosso|red|mutation|mutazione|prova|quote|cita)\b') { $problems.Add("Criteri $($c[0]): no proof named") }
    }
}

if ($text -match '\{\{[^}\r\n]*\}\}') { $problems.Add('unfilled {{placeholder}} left from the template') }
if (-not $counts.ContainsKey('worktree')) { $warnings.Add('no Worktree line (agent cannot verify it is in the right tree)') }

# TOKEN1: stable cache prefix. Text before the first label line (comments aside) must not carry a timestamp or an ID.
$pre = New-Object System.Text.StringBuilder
foreach ($line in ($text -split "`r?`n")) {
    if ([regex]::IsMatch($line, $labelRx, 'IgnoreCase')) { break }
    [void]$pre.AppendLine($line)
}
$preText = [regex]::Replace($pre.ToString(), '(?s)<!--.*?-->', '')
if ($preText -match '\b\d{4}-\d{2}-\d{2}\b|\b\d{1,2}:\d{2}(:\d{2})?\b|\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b|\bsession_\w+|\b(?:run|session|request)\s*(?:id|#)\b') {
    $warnings.Add('timestamp or ID before the variable part (put it after the fixed instructions: stable prefix for the prompt cache)')
}

foreach ($w in $warnings) { Write-Output "WARN $w" }
if ($problems.Count -gt 0) {
    Write-Output 'BRIEF FAIL'
    foreach ($p in $problems) { Write-Output "- $p" }
    exit 1
}
Write-Output 'BRIEF OK'
exit 0
