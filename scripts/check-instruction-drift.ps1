<#
.SYNOPSIS
  Deterministic drift check between CLAUDE.md and AGENTS.md and the repo (AUTO2). No AI, no network.
  (a) every file/dir path or script name in backticks in CLAUDE.md and AGENTS.md exists under -Root
      (URLs, globs, placeholders such as <x>, %VAR%, absolute/external paths, URL routes and -Ignore matches are skipped);
  (b) every agent in the CLAUDE.md delegation table has .claude/agents/<name>.md and every agent file is in the table;
  (c) every scripts/*.ps1 named anywhere in CLAUDE.md exists.
  Output: one line per problem, then "DRIFT OK" or "DRIFT FAIL n". Read-only.
.PARAMETER Root
  Repo root (default: parent of this scripts/ directory).
.PARAMETER Ignore
  Regexes of backticked tokens to skip. Default skips external design docs (NN_NAME.md) and generated build dirs.
.NOTES
  Exit codes: 0 no drift, 1 drift found, 2 usage / unreadable or malformed input (fail closed).
#>
param(
    [string]$Root = '',
    [string[]]$Ignore = @('^\d{2}_[A-Za-z0-9_]+\.md$', '^(bin|obj|TestResults)/?$')
)
$ErrorActionPreference = 'Stop'
$maxBytes = 1MB

function Fail2([string]$msg) { Write-Output "USAGE/INPUT ERROR: $msg"; exit 2 }

if ([string]::IsNullOrWhiteSpace($Root)) { $Root = Split-Path $PSScriptRoot -Parent }
try { $rootFull = [IO.Path]::GetFullPath($Root) } catch { Fail2 "bad -Root: $Root" }
if (-not [IO.Directory]::Exists($rootFull)) { Fail2 "root not found: $rootFull" }
$rootFull = $rootFull.TrimEnd('\', '/')
$rootPrefix = $rootFull + [IO.Path]::DirectorySeparatorChar

function ReadDoc([string]$name) {
    $p = Join-Path $rootFull $name
    if (-not [IO.File]::Exists($p)) { Fail2 "$name not found under root" }
    $len = (New-Object IO.FileInfo $p).Length
    if ($len -gt $maxBytes) { Fail2 "$name larger than $maxBytes bytes" }
    $bytes = [IO.File]::ReadAllBytes($p)
    if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { Fail2 "$name contains NUL bytes (not text)" }
    $enc = New-Object System.Text.UTF8Encoding($false, $true)
    try { $t = $enc.GetString($bytes) } catch { Fail2 "$name is not valid UTF-8" }
    if ($t.Length -gt 0 -and $t[0] -eq [char]0xFEFF) { $t = $t.Substring(1) }
    return ($t -replace "`r`n", "`n" -replace "`r", "`n")
}

$claude = ReadDoc 'CLAUDE.md'
$agents = ReadDoc 'AGENTS.md'

$problems = New-Object System.Collections.Generic.List[string]
$seen = @{}
function Problem([string]$key, [string]$line) {
    if ($seen.ContainsKey($key)) { return }
    $seen[$key] = $true
    $problems.Add($line)
}

$extRx = '\.(md|ps1|psm1|json|jsonc|cs|csproj|sln|slnx|props|targets|yml|yaml|kt|kts|html|js|css|txt|toml|xml|sh|py)$'

function PathExists([string]$rel, [ref]$why) {
    $isDir = $rel.EndsWith('/') -or $rel.EndsWith('\')
    try { $full = [IO.Path]::GetFullPath((Join-Path $rootFull ($rel -replace '/', '\'))) } catch { $why.Value = 'invalid path'; return $false }
    $cmp = $full.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if (-not ($cmp -eq $rootPrefix -or $full.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase))) { $why.Value = 'escapes repo root'; return $false }
    if ($isDir) { return [IO.Directory]::Exists($full) }
    return ([IO.File]::Exists($full) -or [IO.Directory]::Exists($full))
}

function Candidates([string]$token) {
    $t = $token.Trim()
    if ($t -eq '') { return @() }
    foreach ($rx in $Ignore) { if ($t -match $rx) { return @() } }
    if ($t -match '[<>*?%\u2026|"$]|://|^[A-Za-z]:[\\/]|^\\\\|^/|^~') {
        # placeholders / globs / URLs / absolute: still harvest plain repo scripts from multi-word tokens
        $out = @()
        foreach ($m in [regex]::Matches($t, '(?<![\w./\\-])scripts/[A-Za-z0-9_.\-]+\.ps1')) { $out += $m.Value }
        return $out
    }
    $parts = @($t -split '\s+' | Where-Object { $_ })
    $out = @()
    if ($parts.Count -eq 1) {
        $p = $parts[0].TrimEnd('.', ',', ';', ':')
        if ($p.StartsWith('-')) { return @() }
        if ($p.Contains('/') -or $p.Contains('\') -or $p -match $extRx) { $out += $p }
    } else {
        foreach ($p0 in $parts) {
            $p = $p0.Trim('"', "'").TrimEnd('.', ',', ';', ':')
            if ($p.StartsWith('-')) { continue }
            if ($p -match $extRx) { $out += $p }
        }
    }
    return $out
}

function CheckBackticks([string]$file, [string]$text) {
    $noFence = [regex]::Replace($text, '(?ms)^```.*?^```', '')
    foreach ($m in [regex]::Matches($noFence, '`([^`\n]+)`')) {
        $tok = $m.Groups[1].Value
        foreach ($c in (Candidates $tok)) {
            $skip = $false
            foreach ($rx in $Ignore) { if ($c -match $rx) { $skip = $true } }
            if ($skip) { continue }
            $why = ''
            $ok = PathExists $c ([ref]$why)
            if (-not $ok) {
                $reason = if ($why) { $why } else { 'missing' }
                Problem ("path|$file|$c") "${file}: path '$c' $reason"
            }
        }
    }
}

# (a)
CheckBackticks 'CLAUDE.md' $claude
CheckBackticks 'AGENTS.md' $agents

# (c) scripts named anywhere in CLAUDE.md (prose too); duplicates of (a) are suppressed by key
foreach ($m in [regex]::Matches($claude, '(?<![\w./\\-])scripts/[A-Za-z0-9_.\-]+\.ps1')) {
    $c = $m.Value
    $why = ''
    if (-not (PathExists $c ([ref]$why))) { Problem ("path|CLAUDE.md|$c") "CLAUDE.md: path '$c' missing" }
}

# (b) delegation table
$tableNames = New-Object System.Collections.Generic.List[string]
$inTable = $false
foreach ($ln in ($claude -split "`n")) {
    if ($ln -match '^\|\s*Agent\s*\|') { $inTable = $true; continue }
    if (-not $inTable) { continue }
    if ($ln -notmatch '^\|') { break }
    if ($ln -match '^\|\s*-+') { continue }
    if ($ln -match '^\|\s*`([^`]+)`\s*\|') { $tableNames.Add($Matches[1]) }
    else { Problem ("row|$ln") "CLAUDE.md: delegation table row without a backticked agent name: $($ln.Substring(0, [Math]::Min(60, $ln.Length)))" }
}
if (-not $inTable -or $tableNames.Count -eq 0) {
    Problem 'table|none' 'CLAUDE.md: delegation table (header "| Agent |") not found or empty'
}
$agentDir = Join-Path $rootFull '.claude\agents'
$files = @()
if ([IO.Directory]::Exists($agentDir)) {
    $files = @([IO.Directory]::GetFiles($agentDir, '*.md') | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) })
}
else { Problem 'agents|nodir' 'repo: .claude/agents/ directory missing' }
$dup = @{}
foreach ($n in $tableNames) {
    if ($dup.ContainsKey($n)) { Problem ("dup|$n") "CLAUDE.md: agent '$n' listed twice in the delegation table"; continue }
    $dup[$n] = $true
    if ($n -notmatch '^[A-Za-z0-9][A-Za-z0-9_-]*$') { Problem ("badname|$n") "CLAUDE.md: invalid agent name '$n' in table"; continue }
    if ($files -notcontains $n) { Problem ("noagent|$n") "CLAUDE.md: table agent '$n' has no .claude/agents/$n.md" }
}
foreach ($f in $files) {
    if (-not $dup.ContainsKey($f)) { Problem ("notable|$f") ".claude/agents/${f}.md is not in the CLAUDE.md delegation table" }
}

foreach ($p in $problems) { Write-Output $p }
if ($problems.Count -eq 0) { Write-Output 'DRIFT OK'; exit 0 }
Write-Output "DRIFT FAIL $($problems.Count)"
exit 1
