# CLOUDWATCH1 self-test (throwaway dir only, no network): scripts/cloud-watch.ps1 classifies launched cloud runs.
# Fake runs/inbox/heads files; -Now is fixed so every case is deterministic.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$watch = Join-Path $repo 'scripts/cloud-watch.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("cloudwatch-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
$script:fail = 0
$utf8 = New-Object Text.UTF8Encoding($false)
function Check([string]$n, [bool]$ok) { if ($ok) { Write-Output "PASS $n" } else { Write-Output "FAIL $n"; $script:fail++ } }
function Put([string]$name, [string]$text) { $p = Join-Path $tmp $name; [IO.File]::WriteAllText($p, $text, $utf8); $p }
function Run([string[]]$a) {
    $ErrorActionPreference = 'Continue'
    $o = (& powershell -NoProfile -File $watch @a 2>&1 | Out-String)
    [pscustomobject]@{ Out = $o; Code = $LASTEXITCODE }
}
function Line([string]$out, [string]$id) {
    foreach ($l in ($out -split "`r?`n")) { if ($l -match ('^' + [regex]::Escape($id) + ' ')) { return $l } }
    return ''
}
function Sha([string]$p) { (Get-FileHash -LiteralPath $p -Algorithm SHA256).Hash }

$now = '2026-10-29T12:00:00Z'
$runsJson = '{' +
    '"B1": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "https://claude.ai/code/session_b1", "trigger": "trig_b1"},' +
    '"N1": {"status": "launched", "since": "2026-10-29T11:30:00Z", "url": "", "trigger": "trig_n1"},' +
    '"N2": {"status": "launched", "since": "2026-10-29T11:55:00Z", "url": "", "trigger": "trig_n2"},' +
    '"L1": {"status": "launched", "since": "2026-10-29T09:00:00Z", "url": "", "trigger": "trig_l1"},' +
    '"W1": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "trig_w1"},' +
    '"D1": {"status": "launched", "since": "2026-10-29T10:00:00Z", "url": "", "trigger": "trig_d1"},' +
    '"R1": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "trig_r1"},' +
    '"K1": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "trig_k1"},' +
    '"P1": {"status": "launched", "since": "2026-10-29T11:40:00Z", "url": "", "trigger": "trig_p1"},' +
    '"Q1": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "trig_q1"},' +
    '"V1": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "trig_v1"},' +
    '"G1": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "trig_g1"},' +
    '"A2": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "trig_a2"},' +
    '"V2": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "trig_v2"},' +
    '"X1": {"status": "merged", "since": "2026-10-28T10:00:00Z", "url": "", "trigger": "trig_x1"}}'
$runs = Put 'runs.json' $runsJson
# non-ASCII built from code points: Windows PowerShell 5.1 reads a BOM-less script as ANSI
$blue = [char]::ConvertFromUtf32(0x1F535); $green = [char]::ConvertFromUtf32(0x1F7E2); $red = [char]::ConvertFromUtf32(0x1F534)
$dot = [string][char]0x00B7; $bar = ([string][char]0x2501) * 3; $tick = [string][char]0x2705
# both inbox shapes cloud-notify.sh produces: plain fallback "[cloud] KIND ID HHMMZ" and the HTML v2 header (flattened to one line)
$inbox = Put 'inbox.txt' ([char]0xFEFF + "[cloud] ACK B1 11:01Z started`r`n" +
    "[cloud] BLOCKED B1 11:05Z gitleaks install failed`tdettaglio`r`n" +
    "[cloud] ACK N10 11:31Z started`r`n" +
    "$blue <b>AVVIATA</b> $dot <code>L1</code> $dot 09:01Z $bar started`r`n" +
    "[cloud] ACK W1 11:02Z started`r`n" +
    "[cloud] ACK D1 10:01Z started`r`n" +
    "$green <b>RAPPORTO</b> $dot <code>D1</code> $dot 11:40Z $bar ESITO $tick fatto &amp; verificato`r`n" +
    "[cloud] REPORT D1 11:40Z replay`r`n" +
    "[cloud] INFO N1 11:40Z note: wait for ACK N1 later`r`n" +
    "N1 nota libera: REPORT N1 non ancora`r`n" +
    "[cloud] ACK R1 11:01Z started`r`n" +
    "[cloud] REPORT R1 11:50Z fatto`r`n" +
    "$red <b>BLOCCO</b> $dot <code>K1</code> $dot 11:10Z $bar serve token`r`n" +
    "[cloud] ACK P1 10:01Z started (earlier launch)`r`n" +
    "[cloud] REPORT P1 10:30Z earlier launch`r`n" +
    "[cloud] ACK Q1 2026-10-28T11:30Z started (yesterday, same HH:MM window)`r`n" +
    "[cloud] ACK V1 2026-10-29T11:05Z started`r`n" +
    "$red BLOCCATA $dot G1 $dot 11:10Z resend senza HTML`r`n" +
    "[cloud] ACK G1 11:01Z started`r`n" +
    "$blue AVVIATA $dot A2 $dot 11:01Z started`r`n" +
    "[cloud] ACK V2 2026-10-30T11:05Z started (dated in the future)`r`n")
$heads = Put 'heads.txt' ("1111111111111111111111111111111111111111`trefs/heads/task/W1`n" +
    "2222222222222222222222222222222222222222`trefs/heads/task/D1`n" +
    "3333333333333333333333333333333333333333`trefs/heads/task/L10`n" +
    "4444444444444444444444444444444444444444`trefs/heads/task/P1`n")
$before = @((Sha $runs), (Sha $inbox), (Sha $heads))
$filesBefore = @(Get-ChildItem -LiteralPath $tmp -Force).Count
$base = @('-RunsFile', $runs, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now)

try {
    # the temp dir is not a git repo: any git ls-remote would fail (exit 2), so a non-2 result proves no network/git call
    Push-Location -LiteralPath $tmp
    $r = Run $base
    Check 'offline_with_fixtures: exit is not 2 with -Heads outside any repo' ($r.Code -ne 2)
    Check 'offline_with_fixtures: one line per launched run, merged skipped' (($r.Out -split "`r?`n" | Where-Object { $_ -match '^\S+ [A-Z]+' -and $_ -notmatch '^SUMMARY ' }).Count -eq 14 -and (Line $r.Out 'X1') -eq '')
    $nh = Run @('-RunsFile', $runs, '-InboxFile', $inbox, '-Now', $now)
    Check 'offline_with_fixtures: without -Heads the git fallback runs and fails closed here (exit 2)' ($nh.Code -eq 2)
    Pop-Location

    Check 'blocked: BLOCKED state with first line of reason' ((Line $r.Out 'B1') -match '^B1 BLOCKED .*gitleaks install failed')
    Check 'blocked: control chars stripped from reason' (-not ((Line $r.Out 'B1') -match "`t"))
    Check 'blocked: BLOCCO (HTML v2 kind) counts as BLOCKED' ((Line $r.Out 'K1') -match '^K1 BLOCKED .*serve token')
    Check 'noack: launched 30 min ago without ACK (ACK N10, INFO text and free text naming ACK/REPORT are not ACK N1)' ((Line $r.Out 'N1') -match '^N1 NOACK ')
    Check 'nobranch: REPORT without task branch is an alert' ((Line $r.Out 'R1') -match '^R1 NOBRANCH ')
    Check 'replay: ACK/REPORT older than since (relaunch, same ID, old branch) do not count' ((Line $r.Out 'P1') -match '^P1 NOACK ')
    Check 'replay: dated header from an earlier day does not count' ((Line $r.Out 'Q1') -match '^Q1 NOACK ')
    Check 'dated header of this launch counts as ACK' ((Line $r.Out 'V1') -match '^V1 STARTED ')
    Check 'blocked: plain-text resend of BLOCCATA (HTML rejected) still counts' ((Line $r.Out 'G1') -match '^G1 BLOCKED .*resend senza HTML')
    Check 'forgery: plain-text AVVIATA (alert-suppressing kind) is not an ACK' ((Line $r.Out 'A2') -match '^A2 NOACK ')
    Check 'replay: dated header later than -Now does not count' ((Line $r.Out 'V2') -match '^V2 NOACK ')
    $nonAscii = @(@($watch, $PSCommandPath) | Where-Object { [IO.File]::ReadAllText($_) -match '[^\x00-\x7F]' })
    Check 'encoding: scripts are ASCII-only (Windows PowerShell 5.1 reads BOM-less files as ANSI)' ($nonAscii.Count -eq 0)
    $highBytes = @(@($watch, $PSCommandPath) | Where-Object { @([IO.File]::ReadAllBytes($_) | Where-Object { $_ -gt 127 }).Count -gt 0 })
    Check 'ascii_only: no byte > 127 in cloud-watch.ps1 or this self-test' ($highBytes.Count -eq 0)
    Check 'noack: launched 5 min ago without ACK is not NOACK yet' ((Line $r.Out 'N2') -match '^N2 PENDING ')
    Check 'late: ACK (HTML header), no branch (task/L10 is not task/L1), 180 min' ((Line $r.Out 'L1') -match '^L1 LATE ')
    Check 'working: ACK and branch, no REPORT' ((Line $r.Out 'W1') -match '^W1 WORKING ')
    Check 'done: REPORT (HTML and replayed plain) and branch' ((Line $r.Out 'D1') -match '^D1 DONE ')
    $hint = ' next: stato.py cloud-end {0} --usd <USD>'
    Check 'done_hint: DONE line ends with the fixed close hint for the same ID' ((Line $r.Out 'D1') -cmatch ('^D1 DONE .*' + [regex]::Escape(($hint -f 'D1')) + '$'))
    Check 'doc_hint: header comment shows the same close hint' ([IO.File]::ReadAllText($watch).Contains(($hint -f '<ID>')))
    Check 'done_hint: only DONE lines carry the hint' (@($r.Out -split "`r?`n" | Where-Object { $_ -match 'next: ' }).Count -eq 1)
    $sumRuns = Put 'sum.json' ('{"B1": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "t"},' +
        ' "D1": {"status": "launched", "since": "2026-10-29T10:00:00Z", "url": "", "trigger": "t"},' +
        ' "D3": {"status": "launched", "since": "2026-10-29T10:00:00Z", "url": "", "trigger": "t"},' +
        ' "W1": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "t"}}')
    $sumInbox = Put 'suminbox.txt' ("[cloud] ACK B1 11:01Z started`n[cloud] BLOCKED B1 11:05Z stop`n[cloud] ACK D1 10:01Z started`n" +
        "[cloud] REPORT D1 11:40Z fatto`n[cloud] ACK D3 10:01Z started`n[cloud] REPORT D3 11:41Z fatto`n[cloud] ACK W1 11:02Z started`n")
    $sumHeads = Put 'sumheads.txt' ("2222222222222222222222222222222222222222`trefs/heads/task/D1`n" +
        "5555555555555555555555555555555555555555`trefs/heads/task/D3`n1111111111111111111111111111111111111111`trefs/heads/task/W1`n")
    $s = Run @('-RunsFile', $sumRuns, '-InboxFile', $sumInbox, '-Heads', $sumHeads, '-Now', $now)
    $sumLines = @($s.Out -split "`r?`n" | Where-Object { $_ -ne '' })
    Check 'summary_line: one SUMMARY line, last, with true counts (1 BLOCKED, 2 DONE, 1 WORKING)' (@($sumLines | Where-Object { $_ -match '^SUMMARY ' }).Count -eq 1 -and $sumLines[-1] -ceq 'SUMMARY alerts=1 done=2 working=1')
    Check 'done_hint: every DONE line ends with the hint for its own ID (D1, D3)' (@('D1', 'D3' | Where-Object { (Line $s.Out $_) -cmatch ('^' + $_ + ' DONE .*' + [regex]::Escape(($hint -f $_)) + '$') }).Count -eq 2)
    Check 'summary_line: alert wins over DONE in the exit code (1)' ($s.Code -eq 1)
    Check 'summary_line: main fixture counts (alerts=10 done=1 working=1)' ((@($r.Out -split "`r?`n" | Where-Object { $_ -ne '' }))[-1] -ceq 'SUMMARY alerts=10 done=1 working=1')
    $r2 = Run @('-RunsFile', $runs, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now, '-AckMinutes', '40', '-LateMinutes', '200')
    Check 'thresholds: -AckMinutes 40 turns N1 PENDING, -LateMinutes 200 turns L1 STARTED' ((Line $r2.Out 'N1') -match '^N1 PENDING ' -and (Line $r2.Out 'L1') -match '^L1 STARTED ')

    # since without Z is UTC even off-UTC (pwsh 7 ConvertFrom-Json yields an Unspecified DateTime; TZ only matters on Linux/macOS)
    $noZ = Put 'noz.json' '{"T1": {"status": "launched", "since": "2026-10-29T11:30:00", "url": "", "trigger": "t"}}'
    $oldTz = $env:TZ; $env:TZ = 'Asia/Tokyo'
    try { $tz = Run @('-RunsFile', $noZ, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now) } finally { $env:TZ = $oldTz }
    Check 'since without Z is read as UTC under a non-UTC TZ' ((Line $tz.Out 'T1') -match '^T1 NOACK nessun ACK dopo 30 min')
    Check 'exit_codes: 1 when any BLOCKED/NOACK/LATE' ($r.Code -eq 1)
    $okRuns = Put 'ok.json' '{"W1": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "t"}, "D1": {"status": "launched", "since": "2026-10-29T10:00:00Z", "url": "", "trigger": "t"}}'
    $ok = Run @('-RunsFile', $okRuns, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now)
    Check 'exit_codes: 3 when no alert and at least one DONE (slot to close)' ($ok.Code -eq 3)
    Check 'exit_done: only DONE and WORKING exits 3' ($ok.Code -eq 3 -and (Line $ok.Out 'D1') -match '^D1 DONE ' -and (Line $ok.Out 'W1') -match '^W1 WORKING ')
    $wRuns = Put 'w.json' '{"W1": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "t"}}'
    Check 'exit_codes: 0 when only WORKING (no alert, no DONE)' ((Run @('-RunsFile', $wRuns, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now)).Code -eq 0)
    Check 'exit_codes: 2 without -RunsFile' ((Run @('-InboxFile', $inbox, '-Heads', $heads, '-Now', $now)).Code -eq 2)
    Check 'exit_codes: 2 on bad -Now' ((Run @('-RunsFile', $runs, '-InboxFile', $inbox, '-Heads', $heads, '-Now', 'yesterday')).Code -eq 2)
    Check 'exit_codes: 2 on negative -AckMinutes' ((Run @('-RunsFile', $runs, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now, '-AckMinutes', '-1')).Code -eq 2)
    $bad = Put 'bad.json' '{"B1": {"status": "launched", "since": '
    Check 'exit_codes: 2 on malformed runs JSON' ((Run @('-RunsFile', $bad, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now)).Code -eq 2)
    $badSince = Put 'badsince.json' '{"Z1": {"status": "launched", "since": "not-a-date", "url": "", "trigger": "t"}}'
    $future = Put 'future.json' '{"F1": {"status": "launched", "since": "2026-10-29T13:00:00Z", "url": "", "trigger": "t"}}'
    Check 'exit_codes: 2 on since in the future (no silent PENDING)' ((Run @('-RunsFile', $future, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now)).Code -eq 2)
    Check 'exit_codes: 2 on unparseable since (fail closed)' ((Run @('-RunsFile', $badSince, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now)).Code -eq 2)
    $badId = Put 'badid.json' '{"../x y": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "t"}}'
    Check 'exit_codes: 2 on an ID outside [A-Za-z0-9._-]' ((Run @('-RunsFile', $badId, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now)).Code -eq 2)
    # the DONE hint echoes the ID: it must match stato.py CLOUD_ID_RE (no leading dash, no trailing newline)
    $dashId = Put 'dashid.json' '{"-h": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "t"}}'
    Check 'hint_id: 2 on an ID with a leading dash (option injection into the hint)' ((Run @('-RunsFile', $dashId, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now)).Code -eq 2)
    $nlId = Put 'nlid.json' '{"D1\n": {"status": "launched", "since": "2026-10-29T11:00:00Z", "url": "", "trigger": "t"}}'
    Check 'hint_id: 2 on an ID with a trailing newline (extra output line)' ((Run @('-RunsFile', $nlId, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now)).Code -eq 2)
    $big = Put 'big.json' ('{"A": "' + ('x' * 2100000) + '"}')
    Check 'exit_codes: 2 on oversize runs file' ((Run @('-RunsFile', $big, '-InboxFile', $inbox, '-Heads', $heads, '-Now', $now)).Code -eq 2)

    Check 'unreadable_inbox: missing inbox file exits 2' ((Run @('-RunsFile', $runs, '-InboxFile', (Join-Path $tmp 'nope.txt'), '-Heads', $heads, '-Now', $now)).Code -eq 2)
    Check 'unreadable_inbox: directory as inbox exits 2' ((Run @('-RunsFile', $runs, '-InboxFile', $tmp, '-Heads', $heads, '-Now', $now)).Code -eq 2)
    Check 'unreadable_inbox: missing heads file exits 2' ((Run @('-RunsFile', $runs, '-InboxFile', $inbox, '-Heads', (Join-Path $tmp 'nope2.txt'), '-Now', $now)).Code -eq 2)
    $nul = Put 'nul.txt' ("[cloud] ACK W1 11:02Z`0started`n")
    Check 'unreadable_inbox: NUL byte in inbox exits 2' ((Run @('-RunsFile', $runs, '-InboxFile', $nul, '-Heads', $heads, '-Now', $now)).Code -eq 2)

    $after = @((Sha $runs), (Sha $inbox), (Sha $heads))
    Check 'read_only: SHA256 of runs, inbox and heads unchanged' (($before -join ',') -eq ($after -join ','))
    Check 'read_only: no new file in the fixture dir' (@(Get-ChildItem -LiteralPath $tmp -Force).Count -eq ($filesBefore + 14))
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:fail -eq 0) { Write-Output 'ALL PASS'; exit 0 }
Write-Output "FAILED $($script:fail)"
exit 1
