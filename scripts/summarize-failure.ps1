<#
.SYNOPSIS
  Shrinks a failing gate log to at most 20 lines before an agent reads it (E5).

.DESCRIPTION
  Pulls the failure-relevant lines out of the log (errors, failed tests, assertion text, with one line of context), asks the
  local model (~/.claude/tools/local-llm/ask.py, read-only triage) to condense them, and prints at most -MaxLines lines in
  total. The model's answer is a CANDIDATE: the header says so and the log path stays printed, so the agent can grep the log.
  If the model is unavailable (no python, no Ollama, error, empty answer, timeout) it prints the last lines of the log instead.
  Nothing is written anywhere; the log is only read.

.EXAMPLE
  powershell -NoProfile -File scripts/summarize-failure.ps1 -Log C:\Users\me\AppData\Local\Temp\ryzhuk-verify-20261016-120000.log
#>
param(
    [Parameter(Mandatory)][string]$Log,
    [string]$AskScript = (Join-Path $env:USERPROFILE '.claude/tools/local-llm/ask.py'),
    [int]$MaxLines = 20,
    [int]$TimeoutSeconds = 120,
    [int]$MaxLineLength = 200
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Log -PathType Leaf)) { Write-Output "summarize-failure: log not found: $Log"; exit 1 }

$control = [regex]'[\x00-\x08\x0B\x0C\x0E-\x1F\x7F]'
function Clean([string]$line) {
    $l = $control.Replace($line, '')
    if ($l.Length -gt $MaxLineLength) { $l = $l.Substring(0, $MaxLineLength - 3) + '...' }
    return $l
}

# Read at most the last 4 MB of the log (a runaway log must not cost memory or model time).
$maxBytes = 4MB
$stream = [IO.File]::Open($Log, 'Open', 'Read', 'ReadWrite')
try {
    if ($stream.Length -gt $maxBytes) { [void]$stream.Seek(-$maxBytes, 'End') }
    $bytes = New-Object byte[] ([int][Math]::Min($stream.Length, $maxBytes))
    $read = 0
    while ($read -lt $bytes.Length) {
        $n = $stream.Read($bytes, $read, $bytes.Length - $read)
        if ($n -le 0) { break }
        $read += $n
    }
}
finally { $stream.Dispose() }
$text = [Text.Encoding]::UTF8.GetString($bytes, 0, $read).TrimStart([char]0xFEFF)
$all = @($text -split "\r?\n" | ForEach-Object { Clean $_ })

function Write-TailSummary {
    $keep = [Math]::Max(1, $MaxLines - 1)
    $tail = @($all | Where-Object { $_.Trim() } | Select-Object -Last $keep)
    Write-Output "SUMMARY (tail of log, no model): $Log"
    $tail | ForEach-Object { Write-Output $_ }
    exit 0
}

# Failure-relevant lines with one line of context, duplicates removed, capped for the model.
$relevant = [regex]'(?i)\b(error|fail(ed|ure|s)?|exception|assert\w*|expected|actual|timeout|timed out)\b|\bwarning [A-Z]+\d+'
$picked = [System.Collections.Generic.SortedSet[int]]::new()
for ($i = 0; $i -lt $all.Count; $i++) {
    if ($relevant.IsMatch($all[$i])) {
        foreach ($j in ($i - 1)..($i + 1)) { if ($j -ge 0 -and $j -lt $all.Count) { [void]$picked.Add($j) } }
    }
}
$seen = [System.Collections.Generic.HashSet[string]]::new()
$excerpt = [System.Collections.Generic.List[string]]::new()
foreach ($i in $picked) {
    if ($all[$i].Trim() -and $seen.Add($all[$i])) { $excerpt.Add($all[$i]) }
    if ($excerpt.Count -ge 300) { break }
}
if ($excerpt.Count -eq 0) { $excerpt.AddRange([string[]]@($all | Where-Object { $_.Trim() } | Select-Object -Last 150)) }
if ($excerpt.Count -eq 0) { Write-Output "SUMMARY: log is empty: $Log"; exit 0 }

if (-not (Test-Path -LiteralPath $AskScript -PathType Leaf)) { Write-TailSummary }

$question = 'This is the failure excerpt of a .NET build/test run. List each failing test or build error, one line each: name, then the key message. At most 15 lines. No advice, no explanation. If nothing failed reply NO_FAILURE.'
$psi = New-Object Diagnostics.ProcessStartInfo
$python = Get-Command python -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $python) { $python = Get-Command py -ErrorAction SilentlyContinue | Select-Object -First 1 }
if (-not $python) { Write-TailSummary }
$psi.FileName = $python.Source
$psi.Arguments = "-X utf8 `"$AskScript`" - `"$question`""
$psi.UseShellExecute = $false
$psi.RedirectStandardInput = $true
$psi.RedirectStandardOutput = $true
$psi.RedirectStandardError = $true
$psi.CreateNoWindow = $true
$psi.StandardOutputEncoding = [Text.Encoding]::UTF8
$psi.EnvironmentVariables['PYTHONUTF8'] = '1'

$answer = $null
$proc = $null
try {
    $proc = [Diagnostics.Process]::Start($psi)
    $outTask = $proc.StandardOutput.ReadToEndAsync()
    $errTask = $proc.StandardError.ReadToEndAsync()
    $payload = [Text.Encoding]::UTF8.GetBytes(($excerpt -join "`n"))
    $writeTask = $proc.StandardInput.BaseStream.WriteAsync($payload, 0, $payload.Length)
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    if ($writeTask.Wait([Math]::Max(1, [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds))) { try { $proc.StandardInput.Close() } catch { } }
    $left = [Math]::Max(1, [int]($deadline - [DateTime]::UtcNow).TotalMilliseconds)
    if ($proc.WaitForExit($left)) {
        if ($proc.ExitCode -eq 0 -and $outTask.Wait(5000)) { $answer = $outTask.Result }
    }
    else {
        try { $proc.Kill() } catch { }   # only the process started here
    }
}
catch { $answer = $null }
finally { if ($proc) { $proc.Dispose() } }

$lines = @()
if ($answer) { $lines = @(($answer -split "\r?\n") | ForEach-Object { Clean $_ } | Where-Object { $_.Trim() }) }
if ($lines.Count -eq 0) { Write-TailSummary }

Write-Output "SUMMARY (local model, a candidate - verify in the log): $Log"
$lines | Select-Object -First ([Math]::Max(1, $MaxLines - 1)) | ForEach-Object { Write-Output $_ }
exit 0
