<#
.SYNOPSIS
  Secret-free summary of STATO.json, events, ledger and cloud costs for AUDIT-PROC (runs on the cloud).
.DESCRIPTION
  Reads the sessions dir (default ~/.claude/tools/sessions), writes docs/audits/data/audit-export.json.
  Whitelist only: no pids, windows, worktree/log paths, user names. Free text is redacted
  (paths, emails, token-like strings, pid/window ids) and the result is re-scanned with the same
  patterns; any hit aborts, deletes a stale OutFile and writes nothing.
  Exit 0 = written, 1 = leak guard tripped, 2 = input missing or unreadable.
#>
param(
  [string]$SessionsDir = (Join-Path $HOME '.claude/tools/sessions'),
  [string]$OutFile = (Join-Path (Split-Path $PSScriptRoot -Parent) 'docs/audits/data/audit-export.json'),
  [int]$MaxEvents = 500
)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$mark = '[REDACTED]'

# Case-sensitive patterns unless (?i). Paths run to end of line/quote because real paths contain spaces.
$leak = @(
  '(?i)\b[a-z]:[\\/][^"''\r\n,;]*',
  '\\\\[\w.$-]+\\[^"''\r\n,;]*',
  '(?i)(?<![\w])~[\\/][^"''\r\n,;]*',
  '(?<![\w:.])/(?:[\w.-]+/)+[\w.-]*',
  '(?i)(?<![\w])\.?claude[\\/][^"''\r\n,;]*',
  '(?i)\bworktrees?[\\/][^"''\r\n,;]*',
  '[\w.+-]+@[\w-]+\.[\w.-]+',
  '\b(?:sk|pk|ghp|gho|ghs|github_pat|xox[abp]|AKIA|AIza)[-_A-Za-z0-9]{8,}',
  '\beyJ[\w-]+\.[\w.-]+',
  '(?i)\b(?:bearer|token|secret|password|passwd|apikey|api_key)\b[\s:=]+\S+',
  '(?i)\bpid\s*[:=]?\s*\d+',
  '(?i)\btask-[\w-]+',
  '\b[A-Fa-f0-9]{32,}\b',
  '(?=[A-Za-z0-9+/_-]*\d)(?=[A-Za-z0-9+/_-]*[A-Za-z])[A-Za-z0-9+/_-]{24,}={0,2}'
)
function Redact([object]$v) {
  if ($null -eq $v) { return $null }
  $t = [string]$v
  for ($i = 0; $i -lt 3; $i++) {
    $before = $t
    foreach ($p in $leak) { $t = [regex]::Replace($t, $p, $mark) }
    if ($t -ceq $before) { break }
  }
  if ($t.Length -gt 300) { $t = $t.Substring(0, 300) + '...' }
  $t
}
function ShortHash([object]$v) { if ($v -and ([string]$v) -match '^[0-9a-f]{7,40}$') { ([string]$v).Substring(0, 7) } else { $null } }
function Fail([int]$code, [string]$msg) {
  Write-Output "AUDIT EXPORT FAIL: $msg"
  if ($code -eq 1 -and (Test-Path -LiteralPath $OutFile)) { Remove-Item -LiteralPath $OutFile -Force -ErrorAction SilentlyContinue }
  exit $code
}

$statoPath = Join-Path $SessionsDir 'STATO.json'
if (-not (Test-Path -LiteralPath $statoPath)) { Fail 2 "missing $statoPath" }
try { $stato = [IO.File]::ReadAllText($statoPath, $utf8) | ConvertFrom-Json } catch { Fail 2 'STATO.json unreadable or malformed' }
if ($null -eq $stato -or $null -eq $stato.task) { Fail 2 'STATO.json has no task section' }

$tasks = foreach ($p in $stato.task.PSObject.Properties) {
  $v = $p.Value
  [ordered]@{
    id = (Redact $p.Name); stato = (Redact $v.stato); avvio = $v.avvio; aggiornato = $v.aggiornato
    tentativi = $v.tentativi; merge = (ShortHash $v.merge); gate_log = [bool]$v.gate_log; note = (Redact $v.note)
  }
}

$events = @()
$evPath = Join-Path $SessionsDir 'eventi.jsonl'
if (Test-Path -LiteralPath $evPath) {
  $events = [IO.File]::ReadAllLines($evPath, $utf8) | Where-Object { $_.Trim() } | Select-Object -Last $MaxEvents | ForEach-Object {
    try { $e = $_ | ConvertFrom-Json } catch { return }
    [ordered]@{ ts = $e.ts; task = (Redact $e.task); da = (Redact $e.da); a = (Redact $e.a); note = (Redact $e.note) }
  }
}

$ledger = @()
$lgPath = Join-Path $SessionsDir 'ledger.md'
if (Test-Path -LiteralPath $lgPath) {
  $cur = $null
  foreach ($line in [IO.File]::ReadAllLines($lgPath, $utf8)) {
    if ($line -match '^## (\d{4}-\d{2}-\d{2}) (\S+) (\S+)\s*(?:-+|\W+)?\s*(.*)$') {
      if ($cur) { $ledger += $cur }
      $cur = [ordered]@{ date = $Matches[1]; task = (Redact $Matches[2]); outcome = (Redact $Matches[3]); title = (Redact $Matches[4]); commits = $null; gate = $null; reviews = $null; tokens = $null }
    } elseif ($cur -and $line -match '^- (commits|gate|reviews|tokens): (.*)$') {
      $k = $Matches[1]; $val = $Matches[2]
      if ($k -eq 'gate') { $val = [regex]::Replace($val, '\([^)]*\)\s*$', '') }   # drop log path
      $cur[$k] = Redact $val
    }
  }
  if ($cur) { $ledger += $cur }
}

$out = [ordered]@{
  generated = (Get-Date).ToString('s'); schema = 1
  stato_versione = $stato.versione; max_task = $stato.risorse.max_task
  costi = [ordered]@{ cloud_usd_stima = $stato.costi.cloud_usd_stima }
  cloud_attiva = [bool]$stato.cloud.attiva
  tasks = @($tasks); events = @($events); ledger = @($ledger)
}
$json = $out | ConvertTo-Json -Depth 6

# Final guard on the serialized text (PS 5.1 escapes [ ] < > as \u00XX only for < > ' &, so decode first).
$probe = ([regex]::Replace($json, '\\u([0-9a-fA-F]{4})', { param($m) [string][char][Convert]::ToInt32($m.Groups[1].Value, 16) })).Replace($mark, '')
foreach ($p in $leak) {
  if ($probe -cmatch $p) { Fail 1 "leak guard pattern '$p' matched near '$($Matches[0])'; nothing written" }
}
$dir = Split-Path $OutFile -Parent
if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
[IO.File]::WriteAllText($OutFile, $json, $utf8)
"AUDIT EXPORT OK tasks=$(@($tasks).Count) events=$(@($events).Count) ledger=$(@($ledger).Count) -> $OutFile"
