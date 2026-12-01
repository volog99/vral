<#
.SYNOPSIS
  Agent usage report (DEC-031): measures every subagent run from the local Claude Code transcripts
  (<ProjectsDir>/<project-slug>/<session-id>/subagents/agent-<id>.jsonl + agent-<id>.meta.json) and groups them
  by Agent x Model x Effort, so the owner can compare configurations in real use.
.DESCRIPTION
  Read-only (never writes), no network, streams each transcript line by line. Prints only aggregates, ids and the
  outcome keyword (PASS/FAIL/BLOCKED/unknown); message text and meta descriptions are never printed (they can hold secrets).
  Exit codes: 0 ok (also when no run matches), 2 usage error or unreadable input.
.PARAMETER ProjectsDir   Default: <user profile>/.claude/projects.
.PARAMETER ProjectFilter Substring of the project slug (case-insensitive); default RyzhukAssistant (worktree slugs match too). Empty = all.
.PARAMETER Since         Only runs that started at or after this date/time (optional).
.PARAMETER Json          Print the raw per-run objects as JSON instead of Markdown.
#>
[CmdletBinding()]
param(
    [string]$ProjectsDir = '',
    [string]$ProjectFilter = 'RyzhukAssistant',
    [string]$Since = '',
    [switch]$Json
)
$ErrorActionPreference = 'Stop'
$inv = [Globalization.CultureInfo]::InvariantCulture
$MaxLineChars = 8 * 1024 * 1024   # longer lines are skipped, never parsed (oversize guard)
$MaxMetaBytes = 1MB
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Stop-Usage([string]$msg) {
    [Console]::Error.WriteLine("agent-usage: $msg")
    exit 2
}

# ---- parameters ----
if (-not $ProjectsDir) {
    $userHome = $env:USERPROFILE
    if (-not $userHome) { $userHome = $env:HOME }
    if (-not $userHome) { Stop-Usage 'no -ProjectsDir and no user profile directory' }
    $ProjectsDir = Join-Path (Join-Path $userHome '.claude') 'projects'
}
if (-not (Test-Path -LiteralPath $ProjectsDir -PathType Container)) { Stop-Usage "projects dir not found: $ProjectsDir" }
if ($ProjectFilter -match '[\\/:]' -or $ProjectFilter -match '\.\.' -or $ProjectFilter -match '[\x00-\x1f]') { Stop-Usage 'invalid -ProjectFilter (a slug fragment, no path characters)' }
$sinceUtc = $null
if ($Since) {
    $parsed = [datetime]::MinValue
    if (-not [datetime]::TryParse($Since, $inv, [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal, [ref]$parsed)) { Stop-Usage "invalid -Since: $Since" }
    $sinceUtc = $parsed
}

# ---- helpers ----
function ConvertTo-Long($v) {
    if ($null -eq $v) { return [long]0 }
    try { $n = [long]$v } catch { return [long]0 }
    if ($n -lt 0) { return [long]0 }
    return $n
}
function ConvertTo-UtcTime($v) {
    if ($null -eq $v) { return $null }
    if ($v -is [datetime]) { return $v.ToUniversalTime() }
    $d = [datetime]::MinValue
    if ([datetime]::TryParse("$v", $inv, [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal, [ref]$d)) { return $d }
    return $null
}
function Get-Label([string]$s, [string]$fallback) {
    # Labels are printed: keep a safe ASCII subset so meta/transcript content cannot inject markup.
    if (-not $s) { return $fallback }
    $t = ($s -replace '[^A-Za-z0-9._-]', '?')
    if ($t.Length -gt 60) { $t = $t.Substring(0, 60) }
    return $t
}
function Get-ModelShort([string]$id) {
    $l = "$id".ToLowerInvariant()
    if ($l.Contains('opus')) { return 'opus' }
    if ($l.Contains('sonnet')) { return 'sonnet' }
    if ($l.Contains('haiku')) { return 'haiku' }
    return 'other'
}
function Get-TopKey([hashtable]$counts, [string]$fallback) {
    $best = $fallback; $bestN = 0
    foreach ($k in ($counts.Keys | Sort-Object)) {
        if ([int]$counts[$k] -gt $bestN) { $best = $k; $bestN = [int]$counts[$k] }
    }
    return $best
}
function Get-Outcome([string]$text) {
    # Uppercase keywords only (case-sensitive): "fail closed" and "passed" in prose are not verdicts.
    if (-not $text) { return 'unknown' }
    if ($text -cmatch '\bBLOCKED\b') { return 'BLOCKED' }
    foreach ($ln in ($text -split "\r?\n")) {
        # strip the template token and zero-failure phrasing, then any FAIL left on the line beats PASS
        $rest = $ln -replace '(?i)PASS\s*/\s*FAIL', ''
        $rest = $rest -replace '(?i)\b(0|no|zero)\s+FAIL(ED|URES?|S)?\b', ''
        $rest = $rest -replace '(?i)\bFAIL(ED|URES?|S)?\s*[:=]?\s*(0|none)\b', ''
        if ($rest -cmatch '\bFAIL(ED|URE)?\b') { return 'FAIL' }
    }
    if ($text -cmatch '\bREMAINING\b' -or $text -cmatch '\bUNVERIFIED\b') { return 'unknown' }
    if ($text -cmatch '\bPASS(ED)?\b') { return 'PASS' }
    return 'unknown'
}
function Read-Meta([string]$path) {
    $meta = @{ AgentType = 'unknown'; Finished = $null }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $meta }
    try {
        if ((Get-Item -LiteralPath $path).Length -gt $MaxMetaBytes) { return $meta }
        $o = [IO.File]::ReadAllText($path, $utf8) | ConvertFrom-Json
        if ($o.agentType) { $meta.AgentType = "$($o.agentType)" }
        if ($null -ne $o.finished -and $o.finished -is [bool]) { $meta.Finished = [bool]$o.finished }
    }
    catch { }
    return $meta
}

# Streams one transcript; returns the per-run object, or $null when it holds no usable assistant line.
function Read-Run([string]$jsonl, [string]$metaPath, [string]$agentId, [string]$project) {
    $msgs = @{}; $tools = @{}; $efforts = @{}
    $first = $null; $last = $null; $spanFirst = $null; $spanLast = $null; $lastText = ''; $lineNo = 0
    $reader = $null
    try {
        $reader = New-Object IO.StreamReader($jsonl, $utf8, $true)
        while ($null -ne ($line = $reader.ReadLine())) {
            $lineNo++
            if ($line.Length -gt $MaxLineChars -or $line.Length -lt 20) { continue }
            # run span: first to last line of ANY type (the prompt-to-first-response latency counts); escaped
            # \"timestamp\" inside message content cannot match this unescaped pattern
            $tm = [regex]::Match($line, '"timestamp"\s*:\s*"([^"]{1,40})"')
            if ($tm.Success) {
                $lt = ConvertTo-UtcTime $tm.Groups[1].Value
                if ($null -ne $lt) {
                    if ($null -eq $spanFirst -or $lt -lt $spanFirst) { $spanFirst = $lt }
                    if ($null -eq $spanLast -or $lt -gt $spanLast) { $spanLast = $lt }
                }
            }
            if ($line -notmatch '"type"\s*:\s*"assistant"') { continue }
            try { $o = $line | ConvertFrom-Json } catch { continue }
            if ($null -eq $o -or "$($o.type)" -ne 'assistant' -or $null -eq $o.message) { continue }
            $m = $o.message
            $ts = ConvertTo-UtcTime $o.timestamp
            if ($null -ne $ts) {
                if ($null -eq $first -or $ts -lt $first) { $first = $ts }
                if ($null -eq $last -or $ts -gt $last) { $last = $ts }
            }
            $id = "$($m.id)"
            if (-not $id) { $id = "line$lineNo" }
            if (-not $msgs.ContainsKey($id)) { $msgs[$id] = @{ Model = "$($m.model)"; In = [long]0; Out = [long]0 } }
            $slot = $msgs[$id]
            if (-not $slot.Model -and $m.model) { $slot.Model = "$($m.model)" }
            $u = $m.usage
            if ($null -ne $u) {
                # one API message may span several lines: count its usage once (field-wise maximum)
                $in = (ConvertTo-Long $u.input_tokens) + (ConvertTo-Long $u.cache_creation_input_tokens) + (ConvertTo-Long $u.cache_read_input_tokens)
                $out = ConvertTo-Long $u.output_tokens
                if ($in -gt $slot.In) { $slot.In = $in }
                if ($out -gt $slot.Out) { $slot.Out = $out }
            }
            if ($o.effort) {
                $e = Get-Label "$($o.effort)" 'default'
                if ($efforts.ContainsKey($e)) { $efforts[$e] = [int]$efforts[$e] + 1 } else { $efforts[$e] = 1 }
            }
            $i = 0
            foreach ($b in @($m.content)) {
                $i++
                if ($b -is [string]) { $lastText = $b; continue }
                if ($null -eq $b) { continue }
                $bt = "$($b.type)"
                if ($bt -eq 'tool_use') {
                    $k = "$($b.id)"
                    if (-not $k) { $k = "L$lineNo-$i" }
                    $tools[$k] = 1
                    # the final report is delivered through a tool call: its message is the latest report text
                    $tn = "$($b.name)"
                    if (($tn -eq 'SubagentHandback' -or $tn -eq 'SendMessage') -and $null -ne $b.input -and $b.input.message -is [string] -and $b.input.message) { $lastText = $b.input.message }
                }
                elseif ($bt -eq 'text' -and $b.text) { $lastText = "$($b.text)" }
            }
        }
    }
    finally { if ($null -ne $reader) { $reader.Dispose() } }
    if ($msgs.Count -eq 0) { return $null }
    if ($null -ne $spanFirst) { $first = $spanFirst }
    if ($null -ne $spanLast) { $last = $spanLast }

    $modelCounts = @{}; $inSum = [long]0; $outSum = [long]0
    foreach ($id in $msgs.Keys) {
        $s = $msgs[$id]
        $inSum += $s.In; $outSum += $s.Out
        $mid = Get-Label $s.Model 'unknown'
        if ($modelCounts.ContainsKey($mid)) { $modelCounts[$mid] = [int]$modelCounts[$mid] + 1 } else { $modelCounts[$mid] = 1 }
    }
    $modelId = Get-TopKey $modelCounts 'unknown'
    $meta = Read-Meta $metaPath
    $agentType = Get-Label $meta.AgentType 'unknown'
    $variant = 'local'
    if ($agentType.StartsWith('cloud-')) { $variant = 'cloud'; $agentType = $agentType.Substring(6) }
    $dur = 0.0
    if ($null -ne $first -and $null -ne $last) { $dur = [math]::Round(($last - $first).TotalMinutes, 2) }
    $startStr = $null; $endStr = $null
    if ($null -ne $first) { $startStr = $first.ToString('yyyy-MM-ddTHH:mm:ssZ', $inv) }
    if ($null -ne $last) { $endStr = $last.ToString('yyyy-MM-ddTHH:mm:ssZ', $inv) }
    return [pscustomobject][ordered]@{
        AgentId      = $agentId
        Project      = $project
        Agent        = $agentType
        Variant      = $variant
        Model        = (Get-ModelShort $modelId)
        ModelId      = $modelId
        Effort       = (Get-TopKey $efforts 'default')
        Start        = $startStr
        End          = $endStr
        DurationMin  = $dur
        Turns        = $msgs.Count
        ToolUses     = $tools.Count
        InputTokens  = $inSum
        OutputTokens = $outSum
        Outcome      = (Get-Outcome $lastText)
        Finished     = $meta.Finished
    }
}

# ---- collect ----
$runs = New-Object System.Collections.ArrayList
$seen = @{}
$skipped = 0
function Test-Plain($item) { return -not ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) }
try {
    $slugs = @(Get-ChildItem -LiteralPath $ProjectsDir -Directory -Force -ErrorAction Stop | Sort-Object Name)
}
catch { Stop-Usage "cannot read projects dir: $($_.Exception.Message)" }
foreach ($slug in $slugs) {
    if (-not (Test-Plain $slug)) { continue }
    if ($ProjectFilter -and $slug.Name.IndexOf($ProjectFilter, [StringComparison]::OrdinalIgnoreCase) -lt 0) { continue }
    $sessions = @(Get-ChildItem -LiteralPath $slug.FullName -Directory -Force -ErrorAction SilentlyContinue | Sort-Object Name)
    foreach ($sess in $sessions) {
        if (-not (Test-Plain $sess)) { continue }
        $sub = Join-Path $sess.FullName 'subagents'
        if (-not (Test-Path -LiteralPath $sub -PathType Container)) { continue }
        $files = @(Get-ChildItem -LiteralPath $sub -File -Force -Filter 'agent-*.jsonl' -ErrorAction SilentlyContinue | Sort-Object Name)
        foreach ($f in $files) {
            if (-not (Test-Plain $f)) { continue }
            $agentId = $f.BaseName.Substring(6)
            if ($seen.ContainsKey($agentId)) { continue }
            $seen[$agentId] = 1
            $metaPath = Join-Path $sub ($f.BaseName + '.meta.json')
            try { $run = Read-Run $f.FullName $metaPath (Get-Label $agentId 'unknown') (Get-Label $slug.Name 'unknown') }
            catch { $skipped++; continue }
            if ($null -eq $run) { continue }
            if ($null -ne $sinceUtc) {
                $st = ConvertTo-UtcTime $run.Start
                if ($null -eq $st -or $st -lt $sinceUtc) { continue }
            }
            [void]$runs.Add($run)
        }
    }
}
$all = @($runs.ToArray() | Sort-Object Start, AgentId)

if ($Json) {
    Write-Output (ConvertTo-Json -InputObject $all -Depth 4)
    exit 0
}

# ---- Markdown ----
function Format-N([double]$v, [string]$fmt) { return $v.ToString($fmt, $inv) }
function Get-Rows($items, [scriptblock]$keyOf) {
    $groups = @{}
    foreach ($r in $items) {
        $k = & $keyOf $r
        if (-not $groups.ContainsKey($k)) { $groups[$k] = New-Object System.Collections.ArrayList }
        [void]$groups[$k].Add($r)
    }
    return $groups
}
function Get-Stats($g) {
    $n = $g.Count
    $pass = @($g | Where-Object { $_.Outcome -eq 'PASS' }).Count
    $blocked = @($g | Where-Object { $_.Outcome -eq 'BLOCKED' }).Count
    $cloud = @($g | Where-Object { $_.Variant -eq 'cloud' }).Count
    return @{
        Runs = $n; Cloud = $cloud; Pass = (100.0 * $pass / $n); Blocked = $blocked
        Turns = (($g | Measure-Object -Property Turns -Average).Average)
        Min = (($g | Measure-Object -Property DurationMin -Average).Average)
        InK = ((($g | Measure-Object -Property InputTokens -Average).Average) / 1000.0)
        OutK = ((($g | Measure-Object -Property OutputTokens -Average).Average) / 1000.0)
    }
}
function Get-StatCells($st) {
    return @("$($st.Runs)", "$($st.Cloud)", (Format-N $st.Pass 'F0'), "$($st.Blocked)", (Format-N $st.Turns 'F1'), (Format-N $st.Min 'F1'), (Format-N $st.InK 'F1'), (Format-N $st.OutK 'F1'))
}
function Get-ModelCell($r) { return "$($r.Model) ($($r.ModelId))" }

if ($all.Count -eq 0) {
    Write-Output 'No agent runs found for the given filter.'
    exit 0
}
$statHead = 'Runs | Cloud | PASS % | BLOCKED | Avg turns | Avg min | Avg in k-tok | Avg out k-tok (lower bound)'
Write-Output '## Agent x Model x Effort'
Write-Output ''
Write-Output "| Agent | Model | Effort | $statHead |"
Write-Output '|---|---|---|---|---|---|---|---|---|---|---|'
$g1 = Get-Rows $all { param($r) "$($r.Agent)`t$(Get-ModelCell $r)`t$($r.Effort)" }
foreach ($k in ($g1.Keys | Sort-Object)) {
    $p = $k -split "`t"
    $cells = @($p[0], $p[1], $p[2]) + (Get-StatCells (Get-Stats $g1[$k]))
    Write-Output ('| ' + ($cells -join ' | ') + ' |')
}
Write-Output ''
Write-Output '## Model'
Write-Output ''
Write-Output "| Model | $statHead |"
Write-Output '|---|---|---|---|---|---|---|---|---|'
$g2 = Get-Rows $all { param($r) Get-ModelCell $r }
foreach ($k in ($g2.Keys | Sort-Object)) {
    $cells = @($k) + (Get-StatCells (Get-Stats $g2[$k]))
    Write-Output ('| ' + ($cells -join ' | ') + ' |')
}
Write-Output ''
Write-Output '## Totals'
Write-Output ''
$starts = @($all | Where-Object { $_.Start } | ForEach-Object { $_.Start } | Sort-Object)
$ends = @($all | Where-Object { $_.End } | ForEach-Object { $_.End } | Sort-Object)
$range = 'n/a'
if ($starts.Count -gt 0 -and $ends.Count -gt 0) { $range = "$($starts[0].Substring(0, 10)) .. $($ends[$ends.Count - 1].Substring(0, 10))" }
$inTot = ($all | Measure-Object -Property InputTokens -Sum).Sum
$outTot = ($all | Measure-Object -Property OutputTokens -Sum).Sum
Write-Output "- Runs: $($all.Count) (cloud: $(@($all | Where-Object { $_.Variant -eq 'cloud' }).Count), unfinished: $(@($all | Where-Object { $_.Finished -eq $false }).Count))"
Write-Output "- Input tokens: $(Format-N ($inTot / 1000.0) 'F1')k, output tokens as recorded (lower bound): $(Format-N ($outTot / 1000.0) 'F1')k"
Write-Output "- Outcome unknown (no keyword in the last text block or SubagentHandback/SendMessage report): $(@($all | Where-Object { $_.Outcome -eq 'unknown' }).Count) of $($all.Count)"
Write-Output "- Date range (UTC): $range"
if ($skipped -gt 0) { Write-Output "- Unreadable transcripts skipped: $skipped" }
exit 0
