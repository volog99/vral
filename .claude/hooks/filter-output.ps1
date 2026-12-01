# PostToolUse / PostToolUseFailure hook for Bash|PowerShell (TOKEN1): shrinks the output of a build or test command to
# "last result line + first N errors + path of the full log" and records the verdict for stop-guard.ps1.
# Payload on stdin (JSON): session_id, tool_input.command, tool_response.stdout/stderr (PostToolUse) or error (PostToolUseFailure).
# Acts only on build/test commands (verify.ps1, close-task.ps1, dotnet build|test, gradlew) whose output is over 40 lines or 4000
# characters. The compact text goes out as hookSpecificOutput.updatedToolOutput; a Claude Code version that ignores that field
# just shows the full output (nothing is lost). The full text is always written to <state>/logs/<session>-<n>.log first.
# Never hides a failure: the compact text always starts with `exit=<code|?> failures=<n>` and keeps the last result line.
# Verdict (RED/GREEN/unknown) and a normalised signature of the first error go to <state>/<session>.json; two identical
# consecutive RED results append one STOP line telling the agent to report instead of retrying.
# Not a security gate: every error fails open (exit 0, no output). State dir and verdict rules: hook-state.ps1 (private dir, only a single plain verify.ps1/close-task.ps1 call records a verdict).
param([int]$MaxErrors = 8)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$ReadCap = 8MB
$MinLines = 40
$MinChars = 4000
$LineCap = 200

function Get-Signature([string]$line) {
    if ($line.Length -gt 600) { $line = $line.Substring(0, 600) }   # cut first: the path pattern is not linear on a huge line
    $s = $line.ToLowerInvariant()
    $s = [regex]::Replace($s, '\[[^\]]*\]\s*$', '')                   # trailing [project] part
    $s = [regex]::Replace($s, '[a-z]:[\\/][^\s:()]*|(?:[\w.-]*[\\/])+[\w.-]+', '<p>')   # paths
    $s = [regex]::Replace($s, '\([\d,]+\)', '')                          # (line,col)
    $s = [regex]::Replace($s, '[0-9a-f]{8}-[0-9a-f-]{27}', '<g>')
    $s = [regex]::Replace($s, '\d+', '#')
    $s = [regex]::Replace($s, '\s+', ' ').Trim()
    if ($s.Length -gt 160) { $s = $s.Substring(0, 160) }
    return $s
}

try {
    . (Join-Path $PSScriptRoot 'hook-state.ps1')
    $stdin = [Console]::OpenStandardInput()
    $ms = New-Object IO.MemoryStream
    $buf = New-Object byte[] 65536
    while (($n = $stdin.Read($buf, 0, $buf.Length)) -gt 0) {
        $ms.Write($buf, 0, $n)
        if ($ms.Length -gt $ReadCap) { exit 0 }
    }
    $raw = $utf8.GetString($ms.ToArray()).TrimStart([char]0xFEFF)
    if (-not $raw.Trim()) { exit 0 }
    $p = $raw | ConvertFrom-Json
    if ($p -isnot [pscustomobject] -or $p.tool_input -isnot [pscustomobject] -or $p.tool_input.command -isnot [string]) { exit 0 }
    $cmd = $p.tool_input.command
    if ($cmd -notmatch '(?i)(?:^|[\s;&|/\\"''])(?:verify\.ps1|close-task\.ps1)(?:\s|$|["''])|\bdotnet\s+(?:build|test|publish)\b|\bgradlew?(?:\.bat)?\s') { exit 0 }

    # Output text: PostToolUse has tool_response.stdout/stderr (or a plain string), PostToolUseFailure has `error`.
    $text = ''
    $failedEvent = ($p.hook_event_name -eq 'PostToolUseFailure')
    $tr = $p.tool_response
    if ($tr -is [string]) { $text = $tr }
    elseif ($tr -is [pscustomobject]) {
        $parts = @()
        foreach ($k in 'stdout', 'stderr', 'output') { if ($tr.$k -is [string] -and $tr.$k) { $parts += $tr.$k } }
        $text = ($parts -join "`n")
    }
    if ($p.error -is [string] -and $p.error) { if ($text) { $text += "`n" }; $text += $p.error }
    if (-not $text.Trim()) { exit 0 }
    $text = $text.Replace([string][char]0, '')

    $lines = @($text -split '\r?\n')
    $exit = '?'
    $m = [regex]::Match($text, '(?m)^Exit code (\d+)')
    if ($m.Success) { $exit = $m.Groups[1].Value }

    # Verdict and counts.
    # Prefix markers as verify.ps1 prints them (`BUILD PASS (20s): 0 errors, 3 warnings`, `TEST PASS fast (45s)`), same set as stop-gate.ps1.
    $resultRx = '^(?:TEST FAIL|BUILD FAIL|BUILD PASS|TEST PASS|GATE SKIP: |Passed!|Failed!)'
    $errRx = '(?i)\berror\s+[A-Z]{1,5}\d{2,5}\b|^\s*Failed\s+\S+|\[FAIL\]|^\s*(?:Unhandled exception|Assert\w*Exception)'
    $lastResult = ''
    $resultLines = New-Object System.Collections.Generic.List[string]
    foreach ($l in $lines) { if ($l -match $resultRx) { $lastResult = $l.Trim(); $resultLines.Add($l.TrimEnd()) } }
    $errLines = New-Object System.Collections.Generic.List[string]
    $seen = @{}
    foreach ($l in $lines) {
        if ($l -match $errRx) {
            $t = $l.Trim()
            if (-not $seen.ContainsKey($t)) { $seen[$t] = $true; $errLines.Add($t) }
        }
    }
    $failures = $errLines.Count
    $fm = [regex]::Match($text, '(?m)^Failed!.*?Failed:\s*(\d+)')
    if ($fm.Success) { $failures = [Math]::Max($failures, [int]$fm.Groups[1].Value) }
    $failMarker = ($lastResult -match '^(?:TEST FAIL|BUILD FAIL|Failed!)')
    $passMarker = ($lastResult -match '^(?:TEST PASS|BUILD PASS|GATE SKIP|Passed!)')
    $red = $failMarker -or $failures -gt 0 -or ($exit -ne '?' -and $exit -ne '0')
    if ($red -and $failures -eq 0) { $failures = 1 }
    $green = (-not $red) -and $passMarker
    if ($failedEvent -and $exit -eq '?' -and -not $failMarker) { $red = $true; if ($failures -eq 0) { $failures = 1 } ; $green = $false }
    if ($exit -eq '?' -and $green) { $exit = '0' }
    if ($exit -eq '?' -and $failedEvent) { $exit = '1' }
    $verdict = 'UNKNOWN'
    if ($red) { $verdict = 'RED' } elseif ($green) { $verdict = 'GREEN' }

    # State.
    $stateDir = Get-StateDir
    if (-not $stateDir) { exit 0 }
    $key = Get-SessionKey $p.session_id
    $stateFile = Join-Path $stateDir ($key + '.json')
    # Only ONE plain verify.ps1 / close-task.ps1 call records a verdict (an echo or a chained command cannot forge GREEN);
    # other build/test commands are compacted but leave the state alone.
    $record = (Test-SingleVerify $cmd) -and (Test-WritableState $stateFile)
    $prev = $null
    if ($record -and (Test-Path -LiteralPath $stateFile -PathType Leaf)) { try { $prev = [IO.File]::ReadAllText($stateFile, $utf8) | ConvertFrom-Json } catch { $prev = $null } }
    $sig = ''
    if ($red) {
        # First error line plus the next two non-empty lines (a failed test's name alone would make different assertions look identical).
        $first = ''
        if ($errLines.Count -gt 0) {
            $idx = [Array]::IndexOf($lines, $lines.Where({ $_.Trim() -eq $errLines[0] }, 'First')[0])
            $first = (@($lines[$idx..([Math]::Min($lines.Count - 1, $idx + 6))] | Where-Object { $_.Trim() } | Select-Object -First 3) -join ' | ')
        }
        elseif ($lastResult) { $first = $lastResult } else { $first = [string]($lines | Where-Object { $_.Trim() } | Select-Object -Last 1) }
        $sig = Get-Signature $first
    }
    $count = 0
    $blocks = 0
    if ($prev -is [pscustomobject] -and $null -ne $prev.blocks) { $blocks = [int]$prev.blocks }
    if ($verdict -eq 'RED') {
        if ($prev -is [pscustomobject] -and $prev.verdict -eq 'RED' -and $prev.sig -eq $sig -and $null -ne $prev.count) { $count = [int]$prev.count + 1 } else { $count = 1 }
    }
    elseif ($verdict -eq 'UNKNOWN' -and $prev -is [pscustomobject]) { $verdict = [string]$prev.verdict; $sig = [string]$prev.sig; if ($null -ne $prev.count) { $count = [int]$prev.count } }
    if ($verdict -eq 'GREEN') { $blocks = 0 }
    if ($record) {
        $st = [ordered]@{ verdict = $verdict; sig = $sig; count = $count; blocks = $blocks }
        [IO.File]::WriteAllText($stateFile, ($st | ConvertTo-Json -Compress), $utf8)
    }
    else { $count = 0 }

    # Compact only big output.
    if ($lines.Count -le $MinLines -and $text.Length -le $MinChars -and $count -lt 2) { exit 0 }
    $logDir = Join-Path $stateDir 'logs'
    $logPath = Join-Path $logDir ('{0}-{1}-{2}.log' -f $key, [DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff'), [Guid]::NewGuid().ToString('N').Substring(0, 8))
    $lb = $utf8.GetBytes($text)
    $lf = New-Object IO.FileStream($logPath, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)   # CreateNew: never writes through an existing file or link
    try { $lf.Write($lb, 0, $lb.Length) } finally { $lf.Dispose() }
    # Logs hold raw tool output: keep them for 3 days only.
    try { Get-ChildItem -LiteralPath $logDir -Filter '*.log' -File | Where-Object { $_.LastWriteTimeUtc -lt [DateTime]::UtcNow.AddDays(-3) } | Remove-Item -Force } catch { }
    if ($failedEvent) {
        # The failed call's own error text is already in the transcript: add only the counts header and the log path.
        $out = "[compact] exit=$exit failures=$failures lines=$($lines.Count)`nfull log: $logPath"
    }
    elseif ($lines.Count -le $MinLines -and $text.Length -le $MinChars) {
        $out = $text.TrimEnd()
    }
    else {
        $sb = New-Object System.Text.StringBuilder
        [void]$sb.AppendLine("[compact] exit=$exit failures=$failures lines=$($lines.Count)")
        # Every result marker line verbatim and in order, at column 0 (stop-gate.ps1 parses them from the transcript text).
        foreach ($rl in $resultLines) { [void]$sb.AppendLine($rl) }
        $shown = 0
        foreach ($e in $errLines) {
            if ($shown -ge $MaxErrors) { break }
            $t = $e; if ($t.Length -gt $LineCap) { $t = $t.Substring(0, $LineCap - 3) + '...' }
            [void]$sb.AppendLine('  ' + $t); $shown++   # indented: an error line must never start like a marker
        }
        if ($errLines.Count -gt $shown) { [void]$sb.AppendLine("... $($errLines.Count - $shown) more error lines in the log") }
        if (-not $lastResult -and $errLines.Count -eq 0) {
            foreach ($l in @($lines | Where-Object { $_.Trim() } | Select-Object -Last 5)) { $t = $l; if ($t.Length -gt $LineCap) { $t = $t.Substring(0, $LineCap - 3) + '...' }; [void]$sb.AppendLine($t) }
        }
        [void]$sb.Append("full log: $logPath")
        $out = $sb.ToString()
    }
    if ($count -ge 2) { $out += "`nSTOP: same error twice ($sig). Do not retry the same fix: put it in the report and stop." }
    # PostToolUseFailure accepts only additionalContext; PostToolUse takes the replacement output.
    $field = if ($failedEvent) { 'additionalContext' } else { 'updatedToolOutput' }
    $json = @{ hookSpecificOutput = @{ hookEventName = [string]$p.hook_event_name; $field = $out } } | ConvertTo-Json -Depth 4 -Compress
    $ob = $utf8.GetBytes($json)
    $so = [Console]::OpenStandardOutput()
    $so.Write($ob, 0, $ob.Length); $so.Flush()
    exit 0
}
catch { exit 0 }
