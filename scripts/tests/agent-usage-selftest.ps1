<#
.SYNOPSIS
  Self-test of scripts/agent-usage.ps1 (DEC-031) on a THROWAWAY fixture tree under %TEMP%.
  Never reads the real ~/.claude/projects (the default-invocation case points HOME/USERPROFILE at the fixture).
  Prints PASS/FAIL per case, exits 1 on any FAIL.
#>
$ErrorActionPreference = 'Stop'
$scripts = Split-Path $PSScriptRoot -Parent
$target = Join-Path $scripts 'agent-usage.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-agent-usage-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$home1 = Join-Path $tmp 'home'
$proj = Join-Path $home1 '.claude/projects'
$proj2 = Join-Path $tmp 'handback/.claude/projects'
$script:runRoot = $proj
$script:fails = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)
$hostExe = $null
foreach ($c in @((Join-Path $PSHOME 'powershell.exe'), (Join-Path $PSHOME 'pwsh.exe'), (Join-Path $PSHOME 'pwsh'))) {
    if (-not $hostExe -and (Test-Path -LiteralPath $c)) { $hostExe = $c }
}
if (-not $hostExe) {
    $gc = Get-Command pwsh -ErrorAction SilentlyContinue
    if ($gc) { $hostExe = $gc.Source }
}
if (-not $hostExe) { Write-Output 'FAIL no PowerShell host found'; exit 1 }
$secret = 'SECRET-TOKEN-xyz123'

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:fails++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string[]]$a, [hashtable]$env = @{}) {
    $p = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    $saved = @{}
    foreach ($k in $env.Keys) { $saved[$k] = [Environment]::GetEnvironmentVariable($k); [Environment]::SetEnvironmentVariable($k, $env[$k]) }
    try {
        $o = @(& $hostExe -NoProfile -File $target @a 2>&1 | ForEach-Object { "$_" })
        $code = $LASTEXITCODE
    }
    finally {
        foreach ($k in $saved.Keys) { [Environment]::SetEnvironmentVariable($k, $saved[$k]) }
        $ErrorActionPreference = $p
    }
    return [pscustomobject]@{ Code = $code; Text = ($o -join "`n"); Lines = $o }
}
function AsstLine([string]$id, [string]$ts, [string]$model, [string]$effort, [object[]]$content, [long[]]$usage) {
    $m = [ordered]@{ id = $id; model = $model; content = $content; usage = [ordered]@{ input_tokens = $usage[0]; cache_creation_input_tokens = $usage[1]; cache_read_input_tokens = $usage[2]; output_tokens = $usage[3] } }
    $o = [ordered]@{ type = 'assistant'; timestamp = $ts; requestedModel = $model }
    if ($effort) { $o['effort'] = $effort }
    $o['message'] = $m
    return ($o | ConvertTo-Json -Depth 8 -Compress)
}
function Txt([string]$t) { return [ordered]@{ type = 'text'; text = $t } }
function Handback([string]$id, [string]$name, [string]$msg) { return [ordered]@{ type = 'tool_use'; id = $id; name = $name; input = [ordered]@{ message = $msg } } }
function Tool([string]$id) { return [ordered]@{ type = 'tool_use'; id = $id; name = 'Bash'; input = [ordered]@{} } }
function NewRun([string]$slug, [string]$session, [string]$id, [string]$agentType, [string[]]$lines, [bool]$finished = $true, [string]$eol = "`n", [bool]$bom = $false) {
    $dir = Join-Path (Join-Path (Join-Path $script:runRoot $slug) $session) 'subagents'
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $body = ($lines -join $eol) + $eol
    $enc = New-Object System.Text.UTF8Encoding($bom)
    [IO.File]::WriteAllText((Join-Path $dir "agent-$id.jsonl"), $body, $enc)
    $meta = [ordered]@{ agentType = $agentType; description = "desc $secret"; finished = $finished }
    [IO.File]::WriteAllText((Join-Path $dir "agent-$id.meta.json"), ($meta | ConvertTo-Json -Compress), $utf8)
}
function Snapshot([string]$root) {
    $sb = New-Object System.Text.StringBuilder
    foreach ($f in @(Get-ChildItem -LiteralPath $root -Recurse -Force | Sort-Object FullName)) {
        $h = ''
        if (-not $f.PSIsContainer) { $h = (Get-FileHash -LiteralPath $f.FullName -Algorithm SHA256).Hash }
        [void]$sb.AppendLine(("{0}|{1}|{2}|{3}" -f $f.FullName, $f.Length, $f.LastWriteTimeUtc.Ticks, $h))
    }
    return $sb.ToString()
}

try {
    $S = 'claude-sonnet-5-5'; $O = 'claude-opus-4-8'
    $slugA = '-home-x-RyzhukAssistant'
    $slugW = '-home-x-RyzhukAssistant--claude-worktrees-t1'
    $slugB = '-home-x-OtherProject'

    # r1: sonnet, old (excluded by -Since), PASS; "PASS/FAIL" line must not read as FAIL. 2 turns.
    NewRun $slugA 'sess-1' 'r1' 'implementatore-script' @(
        (AsstLine 'm1' '2026-10-01T10:00:00.000Z' $S 'high' @((Tool 't1')) @(2, 100, 1000, 50)),
        (AsstLine 'm2' '2026-10-01T10:04:00.000Z' $S 'high' @((Txt "Report`nself-test PASS/FAIL: 12 PASS $secret")) @(3, 0, 1100, 70))
    )
    # r2: sonnet, BLOCKED (worktree slug matches the filter too). 1 turn.
    NewRun $slugW 'sess-2' 'r2' 'implementatore-script' @(
        (AsstLine 'm1' '2026-10-20T10:00:00.000Z' $S 'high' @((Txt 'BLOCKED: need input')) @(1, 10, 100, 20))
    )
    # r3: opus, duplicated message id m1 (3 lines, one API message), malformed line, FAIL line. 2 turns, 2 tool_use.
    NewRun $slugA 'sess-3' 'r3' 'revisore-codice' @(
        (AsstLine 'm1' '2026-10-21T09:00:00.000Z' $O 'xhigh' @((Tool 'ta')) @(5, 200, 2000, 300)),
        '{"type":"assistant","timestamp":"2026-10-21T09:00:30.000Z", BROKEN',
        (AsstLine 'm1' '2026-10-21T09:00:31.000Z' $O 'xhigh' @((Tool 'tb')) @(5, 200, 2000, 300)),
        (AsstLine 'm2' '2026-10-21T09:10:00.000Z' $O 'xhigh' @((Txt "verdict`nFAIL case 3 broken")) @(7, 0, 2500, 400))
    )
    # r4: cloud variant, no effort, no keyword -> unknown, CRLF + BOM, finished=false.
    NewRun $slugA 'sess-4' 'r4' 'cloud-implementatore-script' @(
        (AsstLine 'm1' '2026-10-21T11:00:00.000Z' $S '' @((Txt 'all good')) @(4, 0, 400, 40))
    ) $false "`r`n" $true
    # r5: other project: excluded by the filter.
    NewRun $slugB 'sess-5' 'r5' 'implementatore-dotnet' @(
        (AsstLine 'm1' '2026-10-21T12:00:00.000Z' $S 'high' @((Txt 'PASS')) @(9, 9, 9, 9))
    )
    # r6: no assistant lines -> skipped.
    NewRun $slugA 'sess-6' 'r6' 'esploratore' @('{"type":"user","message":{"content":"hi"}}')
    # r7: non-ASCII session dir, NUL line, oversize line (cap), PASS.
    $nul = '{"type":"assistant","timestamp":"2026-10-21T13:00:00.000Z","message":{"id":"x' + [char]0 + '"}}'
    $big = '{"type":"assistant","timestamp":"2026-10-21T13:00:00.000Z","message":{"id":"big","model":"' + $S + '","content":[{"type":"text","text":"' + ('A' * (9 * 1024 * 1024)) + '"}],"usage":{"input_tokens":999999,"output_tokens":999999}}}'
    NewRun $slugA 'sess-ünï-7' 'r7' 'implementatore-script' @(
        $nul, $big,
        (AsstLine 'm1' '2026-10-21T13:00:00.000Z' $S 'high' @((Txt 'PASS')) @(1, 1, 1, 1))
    )
    # r8: duplicate of r2 (same agent id) under another session dir: counted once.
    NewRun $slugA 'sess-8' 'r2' 'implementatore-script' @(
        (AsstLine 'm1' '2026-10-20T10:00:00.000Z' $S 'high' @((Txt 'BLOCKED: need input')) @(1, 10, 100, 20))
    )

    # Final-report fixtures in a separate projects dir (keeps the counts of sections A-F).
    $script:runRoot = $proj2
    # h1: text "FAIL" earlier, then the SubagentHandback report says PASS -> the handback is the last report block.
    NewRun $slugA 'sess-h' 'h1' 'implementatore-script' @(
        (AsstLine 'm1' '2026-10-22T08:00:00.000Z' $S 'high' @((Txt 'FAIL first attempt')) @(1, 0, 0, 1)),
        (AsstLine 'm2' '2026-10-22T08:01:00.000Z' $S 'high' @((Handback 'th1' 'SubagentHandback' "SELFTEST PASS`nnotes $secret")) @(1, 0, 0, 1))
    )
    # h2: SendMessage report BLOCKED.
    NewRun $slugA 'sess-h' 'h2' 'implementatore-script' @(
        (AsstLine 'm1' '2026-10-22T08:00:00.000Z' $S 'high' @((Handback 'th2' 'SendMessage' 'BLOCKED: no access')) @(1, 0, 0, 1))
    )
    # h3: zero-failure phrasing + PASS -> PASS.
    NewRun $slugA 'sess-h' 'h3' 'implementatore-script' @(
        (AsstLine 'm1' '2026-10-22T08:00:00.000Z' $S 'high' @((Handback 'th3' 'SubagentHandback' "Failed: 0, 0 failed, FAIL: 0, 0 FAIL`nSELFTEST PASS")) @(1, 0, 0, 1))
    )
    # h4: text PASS, then an ordinary tool call (not a report) -> text stays the report; user prompt 10 min earlier.
    NewRun $slugA 'sess-h' 'h4' 'implementatore-script' @(
        '{"type":"user","timestamp":"2026-10-22T07:50:00.000Z","message":{"content":"go \\"timestamp\\":\\"2020-01-01T00:00:00Z\\""}}',
        (AsstLine 'm1' '2026-10-22T08:00:00.000Z' $S 'high' @((Txt 'SELFTEST PASS')) @(1, 0, 0, 1)),
        (AsstLine 'm2' '2026-10-22T08:01:00.000Z' $S 'high' @((Tool 'tz')) @(1, 0, 0, 1))
    )
    # h5: handback with a real failure line.
    NewRun $slugA 'sess-h' 'h5' 'implementatore-script' @(
        (AsstLine 'm1' '2026-10-22T08:00:00.000Z' $S 'high' @((Handback 'th5' 'SubagentHandback' "Gate FAIL: 2 tests red`nDONE partially")) @(1, 0, 0, 1))
    )
    # h6-h10: report formats that must not read as PASS (review RESOCONTO rules 1-3).
    $odd = [ordered]@{ h6 = 'verify: 40 PASS, 2 FAIL'; h7 = "Stopped at turn 40.`nDONE: parser`nREMAINING: tests, gate"; h8 = 'Feature not implemented: API missing'; h9 = 'set OWNER_PASSWORD and BYPASS mode'; h10 = "criteria 1-2 PASS`ncriterion 3 UNVERIFIED" }
    foreach ($k in $odd.Keys) {
        NewRun $slugA 'sess-h' $k 'implementatore-script' @((AsstLine 'm1' '2026-10-22T08:00:00.000Z' $S 'high' @((Handback "t$k" 'SubagentHandback' $odd[$k])) @(1, 0, 0, 1)))
    }
    $script:runRoot = $proj

    $before = (Snapshot (Join-Path $home1 ".claude")) + (Snapshot $proj2)

    # ---- A. JSON per-run content (all runs, filter default) ----
    $r = Run @('-ProjectsDir', $proj, '-Json')
    Check 'json exit 0' ($r.Code -eq 0) "code=$($r.Code) $($r.Text)"
    $runs = @()
    try { $runs = @($r.Text | ConvertFrom-Json) } catch { }
    Check 'filter exclusion + skip no-assistant + dedupe agent id (r1 r2 r3 r4 r7 = 5 runs)' ($runs.Count -eq 5) "count=$($runs.Count)"
    $by = @{}; foreach ($x in $runs) { $by[$x.AgentId] = $x }
    Check 'other project excluded' (-not $by.ContainsKey('r5'))
    Check 'run without assistant lines skipped' (-not $by.ContainsKey('r6'))
    Check 'tokens de-duplicated per message id (r3 input = 5+200+2000 + 7+0+2500)' ($by['r3'] -and $by['r3'].InputTokens -eq 4712) "got=$($by['r3'].InputTokens)"
    Check 'output tokens de-duplicated (r3 = 300+400)' ($by['r3'] -and $by['r3'].OutputTokens -eq 700) "got=$($by['r3'].OutputTokens)"
    Check 'turns = distinct message ids (r3 = 2)' ($by['r3'] -and $by['r3'].Turns -eq 2)
    Check 'tool uses counted (r3 = 2)' ($by['r3'] -and $by['r3'].ToolUses -eq 2)
    Check 'model short + id (r3 opus)' ($by['r3'] -and $by['r3'].Model -eq 'opus' -and $by['r3'].ModelId -eq $O)
    Check 'effort most frequent (r3 xhigh), absent -> default (r4)' ($by['r3'].Effort -eq 'xhigh' -and $by['r4'].Effort -eq 'default')
    Check 'duration minutes (r3 = 10)' ($by['r3'] -and [math]::Abs([double]$by['r3'].DurationMin - 10.0) -lt 0.01) "got=$($by['r3'].DurationMin)"
    Check 'outcome PASS (PASS/FAIL mention is not FAIL)' ($by['r1'] -and $by['r1'].Outcome -eq 'PASS') "got=$($by['r1'].Outcome)"
    Check 'outcome BLOCKED' ($by['r2'] -and $by['r2'].Outcome -eq 'BLOCKED')
    Check 'outcome FAIL' ($by['r3'] -and $by['r3'].Outcome -eq 'FAIL')
    Check 'outcome unknown' ($by['r4'] -and $by['r4'].Outcome -eq 'unknown')
    Check 'cloud- stripped, Variant cloud' ($by['r4'] -and $by['r4'].Agent -eq 'implementatore-script' -and $by['r4'].Variant -eq 'cloud' -and $by['r1'].Variant -eq 'local')
    Check 'Finished from meta' ($by['r4'] -and $by['r4'].Finished -eq $false -and $by['r1'].Finished -eq $true)
    Check 'BOM + CRLF file read (r4 input 404)' ($by['r4'] -and $by['r4'].InputTokens -eq 404) "got=$($by['r4'].InputTokens)"
    Check 'non-ASCII dir + NUL line + oversize line (r7 input 3, PASS)' ($by['r7'] -and $by['r7'].InputTokens -eq 3 -and $by['r7'].Outcome -eq 'PASS') "got=$($by['r7'].InputTokens)"
    Check 'duplicate agent id counted once (r2)' (@($runs | Where-Object { $_.AgentId -eq 'r2' }).Count -eq 1)
    Check 'worktree slug matched by the filter (r2 present)' ($by.ContainsKey('r2'))

    # ---- B. Markdown output ----
    $m = Run @('-ProjectsDir', $proj)
    Check 'markdown exit 0' ($m.Code -eq 0) "code=$($m.Code) $($m.Text)"
    Check 'markdown has three sections' ($m.Text -match '(?m)^## .*Agent' -and $m.Text -match '(?m)^## .*Model' -and $m.Text -match '(?m)^## .*Totals')
    # grouped counts: implementatore-script / sonnet / high = r1 r2 r7 (3 runs, 1 BLOCKED, PASS 2/3 = 67%)
    $row = @($m.Lines | Where-Object { $_ -match '^\| implementatore-script \| sonnet' -and $_ -match '\| high \|' })
    Check 'grouped row implementatore-script x sonnet x high: 3 runs, 67% PASS, 1 BLOCKED' ($row.Count -eq 1 -and $row[0] -match '\| high \| 3 \| 0 \| 67 \| 1 \|') "row=$($row -join '//')"
    $rowD = @($m.Lines | Where-Object { $_ -match '^\| implementatore-script \| sonnet' -and $_ -match '\| default \|' })
    Check 'cloud run grouped under the stripped name, own effort row (1 run, 1 cloud)' ($rowD.Count -eq 1 -and $rowD[0] -match '\| default \| 1 \| 1 \|') "row=$($rowD -join '//')"
    $rowM = @($m.Lines | Where-Object { $_ -match '^\| sonnet' })
    Check 'model-only table: sonnet 4 runs' ($rowM.Count -ge 1 -and ($rowM -join "`n") -match '\| 4 \|')
    Check 'totals: runs and date range' ($m.Text -match 'Runs: 5' -and $m.Text -match '2026-10-01' -and $m.Text -match '2026-10-21')
    Check 'invariant culture (no comma decimals)' ($m.Text -notmatch '\d,\d')
    Check 'no message text or description printed' ($m.Text -notmatch $secret -and $r.Text -notmatch $secret -and $m.Text -notmatch 'need input' -and $m.Text -notmatch 'case 3 broken')

    # ---- C. -Since exclusion ----
    $s = Run @('-ProjectsDir', $proj, '-Json', '-Since', '2026-10-10')
    $sr = @($s.Text | ConvertFrom-Json)
    Check '-Since excludes the old run (r1)' ($s.Code -eq 0 -and $sr.Count -eq 4 -and @($sr | Where-Object { $_.AgentId -eq 'r1' }).Count -eq 0) "count=$($sr.Count)"

    # ---- D. filter other project ----
    $o = Run @('-ProjectsDir', $proj, '-Json', '-ProjectFilter', 'OtherProject')
    $or = @($o.Text | ConvertFrom-Json)
    Check '-ProjectFilter selects the other project only' ($or.Count -eq 1 -and $or[0].AgentId -eq 'r5')

    # ---- E. hostile: wrong/missing arguments, path abuse ----
    Check 'missing ProjectsDir -> exit 2' ((Run @('-ProjectsDir', (Join-Path $tmp 'nope'))).Code -eq 2)
    Check 'ProjectFilter with path separator -> exit 2' ((Run @('-ProjectsDir', $proj, '-ProjectFilter', '../x')).Code -eq 2)
    Check 'ProjectFilter ".." -> exit 2' ((Run @('-ProjectsDir', $proj, '-ProjectFilter', '..')).Code -eq 2)
    Check 'unparsable -Since -> exit 2' ((Run @('-ProjectsDir', $proj, '-Since', 'not-a-date')).Code -eq 2)
    $e = Run @('-ProjectsDir', $proj, '-ProjectFilter', 'NoSuchProjectAnywhere')
    Check 'no matching runs -> exit 0 with a notice' ($e.Code -eq 0 -and $e.Text -match 'No agent runs')

    # ---- F. production default invocation (HOME/USERPROFILE -> fixture), real defaults ----
    $d = Run @() @{ HOME = $home1; USERPROFILE = $home1 }
    Check 'default invocation prints a non-empty table' ($d.Code -eq 0 -and ($d.Lines | Where-Object { $_ -match '^\| implementatore-script' }).Count -ge 1) "code=$($d.Code) $($d.Text)"

    # ---- F2. final report delivered through a tool call ----
    $h = Run @('-ProjectsDir', $proj2, '-Json')
    $hr = @(); try { $hr = @($h.Text | ConvertFrom-Json) } catch { }
    $hb = @{}; foreach ($x in $hr) { $hb[$x.AgentId] = $x }
    Check 'handback: SubagentHandback DONE after an earlier FAIL text -> PASS' ($hb['h1'] -and $hb['h1'].Outcome -eq 'PASS') "got=$($hb['h1'].Outcome)"
    Check 'handback: SendMessage BLOCKED -> BLOCKED' ($hb['h2'] -and $hb['h2'].Outcome -eq 'BLOCKED') "got=$($hb['h2'].Outcome)"
    Check 'handback: implemented + "FAIL: 0" / "0 FAIL" -> PASS' ($hb['h3'] -and $hb['h3'].Outcome -eq 'PASS') "got=$($hb['h3'].Outcome)"
    Check 'ordinary tool call after the report text keeps the text outcome (PASS)' ($hb['h4'] -and $hb['h4'].Outcome -eq 'PASS') "got=$($hb['h4'].Outcome)"
    Check 'handback with a real FAIL line -> FAIL despite DONE' ($hb['h5'] -and $hb['h5'].Outcome -eq 'FAIL') "got=$($hb['h5'].Outcome)"
    Check 'mixed "40 PASS, 2 FAIL" -> FAIL' ($hb['h6'] -and $hb['h6'].Outcome -eq 'FAIL') "got=$($hb['h6'].Outcome)"
    Check 'DONE/REMAINING report -> unknown (never PASS)' ($hb['h7'] -and $hb['h7'].Outcome -eq 'unknown') "got=$($hb['h7'].Outcome)"
    Check '"not implemented" -> unknown' ($hb['h8'] -and $hb['h8'].Outcome -eq 'unknown') "got=$($hb['h8'].Outcome)"
    Check 'OWNER_PASSWORD / BYPASS are not PASS' ($hb['h9'] -and $hb['h9'].Outcome -eq 'unknown') "got=$($hb['h9'].Outcome)"
    Check 'UNVERIFIED report -> unknown (never PASS)' ($hb['h10'] -and $hb['h10'].Outcome -eq 'unknown') "got=$($hb['h10'].Outcome)"
    Check 'duration from the first line of any type (h4 user prompt 11 min before the last line)' ($hb['h4'] -and [math]::Abs([double]$hb['h4'].DurationMin - 11.0) -lt 0.01 -and $hb['h4'].Start -eq '2026-10-22T07:50:00Z') "got=$($hb['h4'].DurationMin) $($hb['h4'].Start)"
    Check 'markdown labels output tokens as a lower bound' ((Run @('-ProjectsDir', $proj2)).Text -match 'out k-tok \(lower bound\)')
    Check 'handback text never printed' ($h.Text -notmatch $secret -and (Run @('-ProjectsDir', $proj2)).Text -notmatch $secret -and $h.Text -notmatch 'no access')

    # ---- G. read-only ----
    $after = (Snapshot (Join-Path $home1 ".claude")) + (Snapshot $proj2)

    Check 'fixture tree unchanged after all runs' ($before -eq $after)
}
finally {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue }
}
if ($script:fails -gt 0) { Write-Output "SELFTEST FAIL ($script:fails)"; exit 1 }
Write-Output 'SELFTEST PASS'
exit 0
