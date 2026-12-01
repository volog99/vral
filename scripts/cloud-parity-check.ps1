<#
.SYNOPSIS
  Mechanical cloud-parity check (CLOUD2 F, zero AI): the prompt template, the repo files it needs and the hash list agree.
.DESCRIPTION
  Rule set = the `cloud-parity:` lines of docs/operations/CLOUD-RUNBOOK.md (9 rules, each implemented below; a different
  number of lines in the runbook fails, so a new rule cannot be added without extending this script).
  Reads the repo files at -Ref (what the cloud clones, e.g. origin/cloud/BASE-1022) or from the working tree when -Ref is empty.
  The template (default docs/process/cloud-prompt.md) and the hash list (default docs/process/cloud-parity.hashes) are launcher
  side and are always read from the working tree. Hash list = `<sha256>  <path>` lines over LF-normalised content; a mismatch
  is STALE (CLAUDE.md, AGENTS.md, settings.json, the reviewer agents, cloud-notify.sh and the template itself changed since
  the list was written): review the change, then run with -UpdateHashes.
  Exit 0 `PARITY OK`, 1 `PARITY FAIL` (reasons listed), 2 usage error.
.EXAMPLE
  powershell -NoProfile -File scripts/cloud-parity-check.ps1 -Ref origin/cloud/BASE-1022
#>
[CmdletBinding()]
param(
    [string]$Root,
    [string]$Ref,
    [string]$Template,
    [string]$Hashes,
    [switch]$UpdateHashes,
    [switch]$SkipHashes
)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
$Root = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
if (-not $Template) { $Template = Join-Path $Root 'docs/process/cloud-prompt.md' }
if (-not $Hashes) { $Hashes = Join-Path $Root 'docs/process/cloud-parity.hashes' }
if ($Ref -and $Ref -notmatch '^[A-Za-z0-9._/@^~-]{1,120}$') { [Console]::Error.WriteLine('cloud-parity: bad -Ref'); exit 2 }
if (-not (Test-Path -LiteralPath $Root -PathType Container)) { [Console]::Error.WriteLine('cloud-parity: -Root is not a directory'); exit 2 }
if (-not (Test-Path -LiteralPath $Template -PathType Leaf)) { [Console]::Error.WriteLine("cloud-parity: template not found: $Template"); exit 2 }

# Files whose content the stable prompt prefix and the review chain depend on (hash list members besides the template).
$hashed = @('CLAUDE.md', 'AGENTS.md', '.claude/settings.json', '.claude/agents/revisore-codice.md', '.claude/agents/revisore-sicurezza.md', 'scripts/cloud-notify.sh', 'docs/operations/CLOUD-RUNBOOK.md')
# Files that must exist at the base regardless of the template text.
$baseline = $hashed + @('docs/process/RECURRING-FINDINGS.md', 'docs/process/SECURITY-PATHS.txt')

$problems = New-Object System.Collections.Generic.List[string]
function Fail([string]$m) { $script:problems.Add($m) }

function GitBytes([string]$spec) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $psi.Arguments = "-C `"$Root`" cat-file blob $spec"
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $p = [Diagnostics.Process]::Start($psi)
    $ms = New-Object IO.MemoryStream
    $p.StandardOutput.BaseStream.CopyTo($ms)
    $null = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    if ($p.ExitCode -ne 0) { return $null }
    , $ms.ToArray()
}
function GitExists([string]$spec) {
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = 'git'
    $psi.Arguments = "-C `"$Root`" cat-file -e $spec"
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $p = [Diagnostics.Process]::Start($psi)
    $null = $p.StandardOutput.ReadToEnd(); $null = $p.StandardError.ReadToEnd(); $p.WaitForExit()
    $p.ExitCode -eq 0
}
function RepoExists([string]$rel) {
    if ($Ref) { return (GitExists "$Ref`:$rel") }
    Test-Path -LiteralPath (Join-Path $Root $rel)
}
function RepoBytes([string]$rel) {
    if ($Ref) { return (GitBytes "$Ref`:$rel") }
    $p = Join-Path $Root $rel
    if (Test-Path -LiteralPath $p -PathType Leaf) { return , [IO.File]::ReadAllBytes($p) }
    $null
}
function Sha([byte[]]$b) {
    $clean = New-Object System.Collections.Generic.List[byte]
    foreach ($x in $b) { if ($x -ne 13) { $clean.Add($x) } }
    $h = [Security.Cryptography.SHA256]::Create()
    ([BitConverter]::ToString($h.ComputeHash($clean.ToArray())) -replace '-', '').ToLowerInvariant()
}

if ($Ref -and -not (GitExists "$Ref`:CLAUDE.md")) { Fail "ref $Ref not resolvable or has no CLAUDE.md" }

$tplText = [IO.File]::ReadAllText($Template, (New-Object Text.UTF8Encoding($false))).Replace([string][char]0, '')
$tplNorm = $tplText.Replace("`r", '')

# Rule 1-3, 5, 6: required statements in the prompt
if ($tplNorm -notmatch 'red-first') { Fail 'rule 1: prompt lacks "red-first"' }
if ($tplNorm -notmatch 'revisore-codice' -or $tplNorm -notmatch 'revisore-sicurezza') { Fail 'rule 2: prompt lacks "revisore-codice" and "revisore-sicurezza"' }
if ($tplNorm -notmatch 'docs/process/RECURRING-FINDINGS\.md') { Fail 'rule 3: prompt lacks docs/process/RECURRING-FINDINGS.md' }
if ($tplNorm -notmatch '15 lines' -or $tplNorm -notmatch 'docs/cloud-reports/<id>\.md') { Fail 'rule 5: prompt lacks "15 lines" or docs/cloud-reports/<id>.md' }
if ($tplNorm -notmatch 'git add -A, git commit, the secret scan') { Fail 'rule 6: prompt must order git add, git commit, then the secret scan, then push' }
if ($tplNorm -notmatch 'Push ONLY task/<id>' -or $tplNorm -notmatch 'Never push main' -or $tplNorm -notmatch 'never force-push') { Fail 'rule 6: prompt lacks the push restrictions (Push ONLY task/<id>, Never push main, never force-push)' }
if ($tplNorm -notmatch 'scripts/verify\.ps1 -Stage build' -or $tplNorm -notmatch 'gitleaks') { Fail 'rule 6: prompt lacks the quiet verify command (scripts/verify.ps1 -Stage build) or "gitleaks"' }

# Rule 4: fixed instructions first, variable text last (stable cache prefix)
$marker = 'TASK (variable part'
$mi = $tplNorm.IndexOf($marker)
if ($mi -lt 0) { Fail 'rule 4: no "TASK (variable part" block' }
else {
    if ($tplNorm.Substring(0, $mi).Contains('{{')) { Fail 'rule 4: placeholder before the TASK block (breaks the cache prefix)' }
    $tail = $tplNorm.Substring($mi)
    foreach ($ph in '{{ID}}', '{{BASE}}', '{{TASK}}') { if (-not $tail.Contains($ph)) { Fail "rule 4: TASK block lacks $ph" } }
    if (-not $tplNorm.TrimEnd().EndsWith('{{TASK}}')) { Fail 'rule 4: text after {{TASK}} (variable text must be last)' }
    if (([regex]::Matches($tplNorm, [regex]::Escape('{{TASK}}'))).Count -ne 1) { Fail 'rule 4: {{TASK}} must occur exactly once' }
}

# Rule 7: nothing that exists only on the local machine
$local = [regex]::Match($tplNorm, '(?i)\b(local-llm|avvio-lavoro|local-first|writing-prompts|superpowers|ollama|stato\.py|MEMORY\.md|as you remember|Telegram bot)\b')
if ($local.Success) { Fail ("rule 7: prompt names a local-only item: " + $local.Value) }

# Rule 8: every repo path named in the fixed prefix exists at the base
$fixed = if ($mi -ge 0) { $tplNorm.Substring(0, $mi) } else { $tplNorm }
$seen = @{}
foreach ($m in [regex]::Matches($fixed, '(?<![\w/.-])((?:docs|scripts|\.claude|src|tests|android)/[\w./<>*{}-]+|CLAUDE\.md|AGENTS\.md)')) {
    $p = $m.Groups[1].Value.TrimEnd('.', ',', ')', ':', ';')
    if ($p -match '[<>*{}]' -or $seen.ContainsKey($p) -or $p.StartsWith('docs/cloud-reports') -or $p -eq 'docs/process/cloud-prompt.md') { continue }
    $seen[$p] = $true
    if (-not (RepoExists $p.TrimEnd('/'))) { Fail "rule 8: path in prompt missing at base: $p" }
}
foreach ($b in $baseline) { if (-not (RepoExists $b)) { Fail "rule 8: required file missing at base: $b" } }

# Rule 9: hash list (files unchanged since the list was written)
$hashRows = @()
if ($UpdateHashes) {
    foreach ($h in $hashed) {
        $bytes = RepoBytes $h
        if ($null -eq $bytes) { Fail "cannot hash $h (missing)"; continue }
        $hashRows += ((Sha $bytes) + '  ' + $h)
    }
    $hashRows += ((Sha ([IO.File]::ReadAllBytes($Template))) + '  docs/process/cloud-prompt.md')
    if ($problems.Count -eq 0) {
        $head = "# cloud-parity hash list (CLOUD2 F): sha256 of LF-normalised content. Regenerate with scripts/cloud-parity-check.ps1 -UpdateHashes after reviewing a change.`n"
        [IO.File]::WriteAllText($Hashes, ($head + ($hashRows -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
        Write-Output "HASHES written: $($hashRows.Count) entries"
    }
}
elseif (-not $SkipHashes) {
    if (-not (Test-Path -LiteralPath $Hashes -PathType Leaf)) { Fail "hash list missing: $Hashes (run -UpdateHashes)" }
    else {
        $listed = @{}
        foreach ($line in [IO.File]::ReadAllLines($Hashes, (New-Object Text.UTF8Encoding($false)))) {
            if ($line -match '^\s*#' -or -not $line.Trim()) { continue }
            if ($line -match '^([0-9a-f]{64})\s+(\S+)\s*$') { $listed[$Matches[2]] = $Matches[1] } else { Fail "hash list: unreadable line" }
        }
        foreach ($h in ($hashed + 'docs/process/cloud-prompt.md')) {
            if (-not $listed.ContainsKey($h)) { Fail "rule 9: $h not in hash list"; continue }
            $bytes = if ($h -eq 'docs/process/cloud-prompt.md') { [IO.File]::ReadAllBytes($Template) } else { RepoBytes $h }
            if ($null -eq $bytes) { Fail "rule 9: $h unreadable"; continue }
            if ((Sha $bytes) -ne $listed[$h]) { Fail "rule 9: STALE $h changed since the hash list was written (review it, then -UpdateHashes)" }
        }
    }
}

# The runbook rule set must be the one implemented here
$rb = $null
if ($Ref) { $rbb = GitBytes "$Ref`:docs/operations/CLOUD-RUNBOOK.md"; if ($rbb) { $rb = [Text.Encoding]::UTF8.GetString($rbb) } }
else { $rbp = Join-Path $Root 'docs/operations/CLOUD-RUNBOOK.md'; if (Test-Path -LiteralPath $rbp) { $rb = [IO.File]::ReadAllText($rbp) } }
if ($rb) {
    $n = ([regex]::Matches($rb, '(?m)^cloud-parity:')).Count
    if ($n -ne 9) { Fail "runbook has $n cloud-parity lines, this script implements 9: extend it" }
}

if ($problems.Count -eq 0) { Write-Output 'PARITY OK (9 rules)'; exit 0 }
Write-Output 'PARITY FAIL'
foreach ($p in $problems) { Write-Output "  - $p" }
exit 1
