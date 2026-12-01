# Self-test for TOKEN1 (execution guards and token saving): filter-output.ps1, stop-guard.ps1, run-ps.sh,
# cloud-cost-report.ps1, the lint-brief stable-prefix warning and the settings.json wiring. Everything runs on throwaway
# files under the temp dir; the hooks get their own RYZHUK_HOOK_STATE. Prints PASS/FAIL per case, exit 1 on any FAIL.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$hooks = Join-Path $root '.claude/hooks'
$filter = Join-Path $hooks 'filter-output.ps1'
$guard = Join-Path $hooks 'stop-guard.ps1'
$wrapper = Join-Path $hooks 'run-ps.sh'
$cost = Join-Path $root 'scripts/cloud-cost-report.ps1'
$lint = Join-Path $root 'scripts/lint-brief.ps1'
$ps = $null
foreach ($n in 'pwsh', 'pwsh.exe', 'powershell.exe') { $c = Join-Path $PSHOME $n; if (Test-Path -LiteralPath $c) { $ps = $c; break } }   # the runtime running this test, as the hooks use
if (-not $ps) { $ps = 'powershell' }
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-token1-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$state = Join-Path $tmp 'state'
$null = New-Item -ItemType Directory -Force -Path $state
$script:bad = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
function Run([string]$exe, [string[]]$argv, [string]$stdin = '', [hashtable]$env = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo $exe
    # .Arguments string (ArgumentList does not exist on .NET Framework / Windows PowerShell 5.1)
    $psi.Arguments = (($argv | ForEach-Object { '"' + ([string]$_ -replace '"', '\"') + '"' }) -join ' ')
    $psi.StandardOutputEncoding = $utf8
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    foreach ($k in $env.Keys) { if ($null -eq $env[$k]) { [void]$psi.EnvironmentVariables.Remove($k) } else { $psi.EnvironmentVariables[$k] = $env[$k] } }
    $p = [System.Diagnostics.Process]::Start($psi)
    $b = $utf8.GetBytes($stdin)
    $p.StandardInput.BaseStream.Write($b, 0, $b.Length); $p.StandardInput.Close()
    $o = $p.StandardOutput.ReadToEnd(); $e = $p.StandardError.ReadToEnd(); $p.WaitForExit()
    [pscustomobject]@{ Code = $p.ExitCode; Out = $o; Err = $e }
}
function Hook([string]$script, $payload) {
    $raw = if ($payload -is [string]) { $payload } else { $payload | ConvertTo-Json -Depth 6 -Compress }
    Run $ps @('-NoProfile', '-File', $script) $raw @{ RYZHUK_HOOK_STATE = $state }
}
function Post([string]$session, [string]$cmd, [string]$text, [string]$event = 'PostToolUse') {
    $p = @{ session_id = $session; hook_event_name = $event; tool_name = 'Bash'; tool_input = @{ command = $cmd } }
    if ($event -eq 'PostToolUse') { $p.tool_response = @{ stdout = $text; stderr = ''; interrupted = $false } } else { $p.error = $text }
    Hook $filter $p
}
function Updated($r) { if (-not $r.Out.Trim()) { return $null }; try { $h = ($r.Out | ConvertFrom-Json).hookSpecificOutput; if ($h.updatedToolOutput) { $h.updatedToolOutput } else { $h.additionalContext } } catch { $null } }

$verify = 'powershell -NoProfile -File scripts/verify.ps1 -Stage fast -NoRestore'
$noise = (1..300 | ForEach-Object { "  Passed Ns.Tests.Case$_ [1 ms]" }) -join "`n"

# --- filter: red case keeps the failure ---
$red = "$noise`n/src/A.cs(10,5): error CS1002: ; expected [/src/A.csproj]`n/src/B.cs(7,1): error CS0103: The name 'x' does not exist [/src/B.csproj]`nFailed!  - Failed:     3, Passed:   297, Skipped:     0, Total:   300`nTEST FAIL (41s)"
$r = Post 's-red' $verify $red 'PostToolUseFailure'
$u = Updated $r
Check 'filter red: exit 0 and compact output produced' ($r.Code -eq 0 -and $u) "code=$($r.Code) out=$($r.Out)"
Check 'filter red (failure event): only the counts header and the log path, no error or marker lines (the transcript already holds them)' ($u -match 'exit=1' -and $u -match 'failures=3' -and $u -notmatch 'error CS1002' -and $u -notmatch 'TEST FAIL' -and $u -notmatch 'Passed Ns') "$u"
Check 'filter red: far smaller than the raw output and names the full log' ($u -and $u.Length -lt ($red.Length / 5) -and $u -match 'full log: \S+') ''
$rp = Post 's-redpost' $verify $red
$up = Updated $rp
Check 'filter red (PostToolUse): last result line and first error are kept' ($up -match 'TEST FAIL \(41s\)' -and $up -match 'error CS1002') "$up"
$logPath = if ($u -match 'full log: (\S+)') { $Matches[1] } else { '' }
Check 'filter red: full log on disk holds the whole output' ($logPath -and (Test-Path -LiteralPath $logPath) -and ((Get-Content -LiteralPath $logPath -Raw) -match 'Case150')) $logPath
$st = Get-Content -LiteralPath (Join-Path $state 's-red.json') -Raw | ConvertFrom-Json
Check 'filter red: state verdict RED' ($st.verdict -eq 'RED') "$($st.verdict)"

# --- filter: green case ---
$green = "$noise`nBUILD PASS (20s)`nTEST PASS"
$r = Post 's-green' $verify $green
$u = Updated $r
Check 'filter green: compact output keeps the pass line' ($u -match 'TEST PASS' -and $u -match 'exit=0' -and $u -match 'failures=0' -and $u.Length -lt ($green.Length / 5)) "$u"
Check 'filter green: state verdict GREEN' ((Get-Content -LiteralPath (Join-Path $state 's-green.json') -Raw | ConvertFrom-Json).verdict -eq 'GREEN') ''

# --- filter: pass-through cases ---
$r = Post 's-small' $verify "TEST PASS"
Check 'filter small output is left untouched' ($r.Code -eq 0 -and -not $r.Out.Trim()) $r.Out
$r = Post 's-other' 'ls -la' $noise
Check 'filter ignores a non-build command' ($r.Code -eq 0 -and -not $r.Out.Trim()) ''
$r = Hook $filter ''
Check 'filter fails open on empty stdin' ($r.Code -eq 0 -and -not $r.Out.Trim()) ''
$r = Hook $filter '{not json'
Check 'filter fails open on bad JSON' ($r.Code -eq 0 -and -not $r.Out.Trim()) ''
$r = Post 's-unk' $verify ($noise + "`nsome text with no verdict marker")
Check 'filter without any marker: a failure word is never hidden (exit and counts shown)' ((Updated $r) -match 'exit=\?') ''

# --- identical consecutive errors ---
$e1 = "$noise`n/src/A.cs(10,5): error CS1002: ; expected [/src/A.csproj]`nBUILD FAIL (5s)"
$e2 = "$noise`n/src/A.cs(99,7): error CS1002: ; expected [/src/A.csproj]`nBUILD FAIL (6s)"
$null = Post 's-rep' $verify $e1 'PostToolUseFailure'
$r = Post 's-rep' $verify $e2 'PostToolUseFailure'
Check 'identical error twice (normalised message): stop-and-report line' ((Updated $r) -match 'STOP: same error twice') ''
Check 'identical error: state count is 2' ((Get-Content -LiteralPath (Join-Path $state 's-rep.json') -Raw | ConvertFrom-Json).count -eq 2) ''

# --- real verify.ps1 line formats, event field, encoding, same test with a different assertion ---
$null = Post 's-real' $verify $red 'PostToolUseFailure'
$realGreen = "$noise`nBUILD PASS (20s): 0 errors, 3 warnings`nTEST PASS fast (45s)`nPassed!  - Failed:     0, Passed:   300, Skipped:     0, Total:   300"
$null = Post 's-real' $verify $realGreen
Check 'real verify lines (BUILD PASS (Ns): ..., TEST PASS fast (Ns)) turn a red state GREEN' ((Get-Content -LiteralPath (Join-Path $state 's-real.json') -Raw | ConvertFrom-Json).verdict -eq 'GREEN') ''
Check 'real verify lines: stop guard allows after the green run' ((Hook $guard @{ session_id = 's-real' }).Code -eq 0) ''
$r = Post 's-field' $verify $red 'PostToolUseFailure'
$o = try { $r.Out | ConvertFrom-Json } catch { $null }
Check 'failure event answers with additionalContext only (updatedToolOutput is not accepted there)' ($o -and $o.hookSpecificOutput.additionalContext -match 'failures=3' -and -not $o.hookSpecificOutput.updatedToolOutput) $r.Out
$u8 = "$noise`n/src/Ä.cs(1,1): error CS1002: Zeichen ü € 日本 ; expected`nBUILD FAIL (3s)"
$r = Post 's-utf8' $verify $u8
Check 'non-ASCII error text comes through intact (UTF-8 stdout)' ((Updated $r) -match 'Ä\.cs' -and (Updated $r) -match 'Zeichen ü € 日本') $r.Out
$multi = "$noise`nBUILD FAIL (5.1s): 45 errors, 0 warnings`n/src/A.cs(1,1): error CS1002: x`nBUILD PASS (20.3s): 0 errors, 3 warnings`nTEST FAIL (41.2s)`nFailed!  - Failed:     2, Passed:   298, Skipped:     0, Total:   300"
$mu = Updated (Post 's-multi' $verify $multi)
$mk = @($mu -split "`n" | Where-Object { $_ -match '^(BUILD|TEST|Failed!|Passed!)' })
Check 'every result marker line is kept verbatim, in order, at column 0 (real one-decimal format)' ($mk.Count -eq 4 -and $mk[0] -match '^BUILD FAIL \(5\.1s\)' -and $mk[1] -match '^BUILD PASS \(20\.3s\)' -and $mk[2] -match '^TEST FAIL \(41\.2s\)' -and $mk[3] -match '^Failed!') ($mk -join ' / ')
Check 'error lines are indented so they never start like a marker' ($mu -match '(?m)^  /src/A\.cs') ''
$null = Post 's-forge' $verify $red 'PostToolUseFailure'
$null = Post 's-forge' 'echo TEST PASS # scripts/verify.ps1' ($noise + "`nTEST PASS")
Check 'a forged pass (echo ... # verify.ps1) does not record GREEN' ((Get-Content -LiteralPath (Join-Path $state 's-forge.json') -Raw | ConvertFrom-Json).verdict -eq 'RED') ''
$onWindows = ($PSVersionTable.PSEdition -eq 'Desktop') -or ($IsWindows -eq $true)
Check 'the state dir is private on Unix (mode 0700) and the log dir exists' ($onWindows -or ((& stat -c %a $state) -eq '700' -and (Test-Path -LiteralPath (Join-Path $state 'logs')))) ''
if (-not $onWindows -and (Get-Command ln -ErrorAction SilentlyContinue)) {
    $realDir = Join-Path $tmp 'real'; $linkDir = Join-Path $tmp 'link'
    $null = New-Item -ItemType Directory -Path $realDir
    & ln -s $realDir $linkDir
    $psi = Run $ps @('-NoProfile', '-File', $filter) ((@{ session_id = 'ln'; hook_event_name = 'PostToolUseFailure'; tool_input = @{ command = $verify }; error = $red } | ConvertTo-Json -Depth 5 -Compress)) @{ RYZHUK_HOOK_STATE = $linkDir }
    Check 'a symlinked state dir is refused (fails open, nothing written through the link)' ($psi.Code -eq 0 -and -not $psi.Out.Trim() -and -not (Get-ChildItem -LiteralPath $realDir -Force)) $psi.Out
}
$logDir = Join-Path $state 'logs'
$null = Post 's-log' $verify $red 'PostToolUseFailure'
$null = Post 's-log' $verify $red 'PostToolUseFailure'
$newLogs = @(Get-ChildItem -LiteralPath $logDir -File | Where-Object { $_.Name -like 's-log-*.log' })
Check 'logs: every run gets its own file (CreateNew, unique names, an earlier log is never rewritten)' ($newLogs.Count -eq 2 -and @($newLogs.Name | Select-Object -Unique).Count -eq 2) "n=$($newLogs.Count)"
$old = Join-Path $logDir 's-old-19990101000000000-aaaaaaaa.log'
$fresh = Join-Path $logDir 's-fresh-29990101000000000-bbbbbbbb.log'
[IO.File]::WriteAllText($old, 'old', $utf8); [IO.File]::WriteAllText($fresh, 'fresh', $utf8)
(Get-Item -LiteralPath $old).LastWriteTimeUtc = [DateTime]::UtcNow.AddDays(-4)
(Get-Item -LiteralPath $fresh).LastWriteTimeUtc = [DateTime]::UtcNow.AddDays(-2)
$null = Post 's-ret' $verify $red 'PostToolUseFailure'
Check 'logs: retention removes a log older than 3 days and keeps a younger one' (-not (Test-Path -LiteralPath $old) -and (Test-Path -LiteralPath $fresh)) ''
if (-not $onWindows -and (Get-Command ln -ErrorAction SilentlyContinue)) {
    $outside = Join-Path $tmp 'outside.txt'
    [IO.File]::WriteAllText($outside, 'keep', $utf8)
    $lnk = Join-Path $logDir 's-link-19990101000000000-cccccccc.log'
    & ln -s $outside $lnk
    (& touch -h -d '5 days ago' $lnk)
    $null = Post 's-ret2' $verify $red 'PostToolUseFailure'
    Check 'logs: retention removes an old symlink but never the file it points to' (-not (Test-Path -LiteralPath $lnk) -and (Get-Content -LiteralPath $outside -Raw) -eq 'keep') ''
    $realLogs = Join-Path $tmp 'reallogs'; $st2 = Join-Path $tmp 'state2'
    $null = New-Item -ItemType Directory -Path $realLogs, $st2
    & ln -s $realLogs (Join-Path $st2 'logs')
    $r2 = Run $ps @('-NoProfile', '-File', $filter) ((@{ session_id = 'lg'; hook_event_name = 'PostToolUseFailure'; tool_input = @{ command = $verify }; error = $red } | ConvertTo-Json -Depth 5 -Compress)) @{ RYZHUK_HOOK_STATE = $st2 }
    Check 'logs: a symlinked logs dir is refused (fails open, nothing written through the link)' ($r2.Code -eq 0 -and -not $r2.Out.Trim() -and -not (Get-ChildItem -LiteralPath $realLogs -Force)) $r2.Out
}
$t1 = "$noise`n  Failed Ns.Tests.Foo [3 ms]`n  Error Message:`n   Assert.Equal() Failure: Expected: 1 Actual: 2`nFailed!  - Failed:     1, Passed:   299, Skipped:     0, Total:   300"
$t2 = "$noise`n  Failed Ns.Tests.Foo [3 ms]`n  Error Message:`n   System.NullReferenceException: Object reference not set`nFailed!  - Failed:     1, Passed:   299, Skipped:     0, Total:   300"
$null = Post 's-diff' $verify $t1 'PostToolUseFailure'
$r = Post 's-diff' $verify $t2 'PostToolUseFailure'
Check 'same failing test with a DIFFERENT assertion is not "the same error twice"' (-not ((Get-Content -LiteralPath (Join-Path $state 's-diff.json') -Raw | ConvertFrom-Json).count -ge 2)) ''
$null = Post 's-diff2' $verify $t1 'PostToolUseFailure'
$null = Post 's-diff2' $verify $t1 'PostToolUseFailure'
Check 'same failing test with the SAME assertion twice is detected' ((Get-Content -LiteralPath (Join-Path $state 's-diff2.json') -Raw | ConvertFrom-Json).count -eq 2) ''

# --- stop guard ---
$r = Hook $guard @{ session_id = 's-red'; stop_hook_active = $false }
Check 'stop guard: red verification blocks (exit 2, reason on stderr)' ($r.Code -eq 2 -and $r.Err.Trim()) "code=$($r.Code)"
$r = Hook $guard @{ session_id = 's-red'; stop_hook_active = $true }
Check 'stop guard: second block still exits 2 (cap is 2, not stop_hook_active)' ($r.Code -eq 2) "code=$($r.Code)"
$r = Hook $guard @{ session_id = 's-red'; stop_hook_active = $true }
Check 'stop guard: third attempt is allowed (cap of 2 blocks)' ($r.Code -eq 0) "code=$($r.Code)"
$r = Hook $guard @{ session_id = 's-green' }
Check 'stop guard: green verification allows' ($r.Code -eq 0) ''
$r = Hook $guard @{ session_id = 's-rep' }
Check 'stop guard: two identical errors allow the stop with ONE report line' ($r.Code -eq 0 -and (($r.Err -split "`n" | Where-Object { $_.Trim() }).Count -eq 1) -and $r.Err -match 'same error twice') "code=$($r.Code) err=$($r.Err)"
$r = Hook $guard @{ session_id = 'never-seen' }
Check 'stop guard: no state allows' ($r.Code -eq 0) ''
$r = Hook $guard '{garbage'
Check 'stop guard: bad JSON fails open' ($r.Code -eq 0) ''
$r = Hook $guard @{ session_id = '../../etc/passwd' }
Check 'stop guard: hostile session id is sanitised, allows' ($r.Code -eq 0) ''

# --- wrapper fails open on a missing interpreter ---
$bash = (Get-Command bash -ErrorAction SilentlyContinue).Source
if ($bash) {
    $null = Post 's-wrapred' $verify $e1 'PostToolUseFailure'
    $r = Run $bash @($wrapper, 'stop-guard.ps1') '{"session_id":"s-wrapred"}' @{ PATH = '/nonexistent'; CLAUDE_PROJECT_DIR = $root; RYZHUK_HOOK_STATE = $state }
    Check 'run-ps.sh: no interpreter on PATH fails open (exit 0) although the state is red' ($r.Code -eq 0 -and -not $r.Err.Trim()) "code=$($r.Code) err=$($r.Err)"
    $r = Run $bash @($wrapper, '../hooks/stop-guard.ps1') '{"session_id":"s-wrapred"}' @{ CLAUDE_PROJECT_DIR = $root; RYZHUK_HOOK_STATE = $state }
    Check 'run-ps.sh: a script name with a path is refused (the same red state would block)' ($r.Code -eq 0 -and -not $r.Err.Trim()) "code=$($r.Code)"
    $r = Run $bash @($wrapper, 'stop-guard.ps1') '{"session_id":"s-green"}' @{ CLAUDE_PROJECT_DIR = $root; RYZHUK_HOOK_STATE = $state }
    Check 'run-ps.sh: runs the hook with stdin (green allows)' ($r.Code -eq 0) "code=$($r.Code)"
    $null = Post 's-wrap' $verify $e1 'PostToolUseFailure'
    $r = Run $bash @($wrapper, 'stop-guard.ps1') '{"session_id":"s-wrap"}' @{ CLAUDE_PROJECT_DIR = $root; RYZHUK_HOOK_STATE = $state }
    Check 'run-ps.sh: passes the hook exit code through (red blocks)' ($r.Code -eq 2) "code=$($r.Code)"
    $r = Run $bash @($wrapper, 'stop-guard.ps1') '{"session_id":"s-never-seen"}' @{ CLAUDE_PROJECT_DIR = $root; RYZHUK_HOOK_STATE = $state }
    Check 'run-ps.sh: no state file allows' ($r.Code -eq 0) ''
}
else { Write-Output 'SKIP run-ps.sh cases: no bash' }

# --- cloud-cost-report ---
$runs = Join-Path $tmp 'cloud-runs.json'
$now = '2026-10-22T12:00:00Z'
$seed = @{
    'T-COST' = @{ status = 'active'; since = '2026-10-22T11:55:00Z'; estimate_usd = 10; actual_usd = 25; last_commit = '2026-10-22T11:58:00Z' }
    'T-OK'   = @{ status = 'active'; since = '2026-10-22T11:55:00Z'; estimate_usd = 10; actual_usd = 15; last_commit = '2026-10-22T11:58:00Z' }
    'T-STALL' = @{ status = 'active'; since = '2026-10-22T11:20:00Z'; estimate_usd = 10; actual_usd = 1 }
    'T-FRESH' = @{ status = 'active'; since = '2026-10-22T11:20:00Z'; estimate_usd = 10; actual_usd = 1; last_commit = '2026-10-22T11:50:00Z' }
}
[IO.File]::WriteAllText($runs, ($seed | ConvertTo-Json -Depth 5), $utf8)
$r = Run $ps @('-NoProfile', '-File', $cost, '-RunsFile', $runs, '-Now', $now, '-NoSend')
$lines = @($r.Out -split "`r?`n" | Where-Object { $_ -match '^NOTIFY ' })
Check 'cost: > 2x estimate is an anomaly' ($r.Code -eq 0 -and @($lines | Where-Object { $_ -match 'T-COST' -and $_ -match 'cost' }).Count -gt 0) $r.Out
Check 'cost: 1.5x estimate is not' (-not ($lines | Where-Object { $_ -match 'T-OK' })) ''
Check 'cost: no commit in 20 minutes is an anomaly' (@($lines | Where-Object { $_ -match 'T-STALL' -and $_ -match 'no commit' }).Count -eq 1) ''
Check 'cost: a commit 10 minutes ago is not' (-not ($lines | Where-Object { $_ -match 'T-FRESH' })) ''
Check 'cost: prints actual vs estimate per run' ($r.Out -match 'RUN T-OK actual=15(\.\d+)? est=10') $r.Out
$saved = Get-Content -LiteralPath $runs -Raw | ConvertFrom-Json
Check '-NoSend previews and records nothing (a preview must not consume the alert)' (-not $saved.'T-COST'.notified) ''
if ($bash) {
    # Real cloud-notify.sh without CLOUD_TG_* only prints "skipped" (nothing leaves the machine): that is NOT a sent notice.
    $noTg = @{ CLOUD_TG_TOKEN = $null; CLOUD_TG_CHAT = $null }
    $r = Run $ps @('-NoProfile', '-File', $cost, '-RunsFile', $runs, '-Now', $now) '' $noTg
    $saved = Get-Content -LiteralPath $runs -Raw | ConvertFrom-Json
    Check 'cost: a skipped notify (no Telegram env) is not recorded as sent' (-not $saved.'T-COST'.notified -and -not $saved.'T-STALL'.notified -and $r.Out -match 'NOTIFY-NOT-SENT T-COST cost') $r.Out
    # Fake cloud-notify.sh next to a copy of the script (the script looks for it in its own directory).
    $fake = Join-Path $tmp 'fake'; $null = New-Item -ItemType Directory -Path $fake
    Copy-Item -LiteralPath $cost -Destination (Join-Path $fake 'cloud-cost-report.ps1')
    $fakeCost = Join-Path $fake 'cloud-cost-report.ps1'
    $fakeSh = Join-Path $fake 'cloud-notify.sh'
    [IO.File]::WriteAllText($fakeSh, "#!/usr/bin/env bash`necho 'cloud-notify: http 500'`nexit 0`n", $utf8)
    $r = Run $ps @('-NoProfile', '-File', $fakeCost, '-RunsFile', $runs, '-Now', $now) '' $noTg
    $saved = Get-Content -LiteralPath $runs -Raw | ConvertFrom-Json
    Check 'cost: http 500 is not recorded as sent' (-not $saved.'T-COST'.notified -and $r.Out -match 'NOTIFY-NOT-SENT T-COST cost') $r.Out
    [IO.File]::WriteAllText($fakeSh, "#!/usr/bin/env bash`necho 'cloud-notify: http 200'`nexit 0`n", $utf8)
    $r = Run $ps @('-NoProfile', '-File', $fakeCost, '-RunsFile', $runs, '-Now', $now) '' $noTg
    $saved = Get-Content -LiteralPath $runs -Raw | ConvertFrom-Json
    Check 'cost: cloud-runs.json keeps the other fields and records the notice after http 200' ($saved.'T-COST'.status -eq 'active' -and @($saved.'T-COST'.notified) -contains 'cost' -and @($saved.'T-STALL'.notified) -contains 'stall') $r.Out
    $r = Run $ps @('-NoProfile', '-File', $fakeCost, '-RunsFile', $runs, '-Now', $now) '' $noTg
    Check 'cost: second pass sends no second notice for the same run and reason' (-not ($r.Out -match '(?m)^NOTIFY ')) $r.Out
}
else { Write-Output 'SKIP cost send/record cases: no bash' }
$otherJson = Join-Path $tmp 'other.json'
[IO.File]::WriteAllText($otherJson, '{"X":{"status":"active","estimate_usd":1,"actual_usd":9}}', $utf8)
$r = Run $ps @('-NoProfile', '-File', $cost, '-RunsFile', $otherJson, '-Id', 'X', '-ActualUsd', '99', '-Now', $now, '-NoSend')
Check 'cost: a file not named cloud-runs*.json is refused (exit 2) and stays unchanged' ($r.Code -eq 2 -and (Get-Content -LiteralPath $otherJson -Raw) -eq '{"X":{"status":"active","estimate_usd":1,"actual_usd":9}}') "code=$($r.Code)"
$r = Run $ps @('-NoProfile', '-File', $cost, '-RunsFile', (Join-Path $tmp 'cloud-runs-missing.json'), '-Now', $now, '-NoSend')
Check 'cost: missing cloud-runs-missing.json is a usage error (exit 2) and is not created' ($r.Code -eq 2 -and -not (Test-Path -LiteralPath (Join-Path $tmp 'cloud-runs-missing.json'))) "code=$($r.Code)"
[IO.File]::WriteAllText($runs, '{bad', $utf8)
$r = Run $ps @('-NoProfile', '-File', $cost, '-RunsFile', $runs, '-Now', $now, '-NoSend')
Check 'cost: unreadable runs file is a usage error and is not overwritten' ($r.Code -eq 2 -and (Get-Content -LiteralPath $runs -Raw) -eq '{bad') ''
# CLOUDGUARD1FIX3: the rewrite takes the same <runsFile>.lock as cloud-launch.ps1 and re-reads the file under it
$lockSeed = '{"T-A":{"status":"launched","url":""}}'
[IO.File]::WriteAllText($runs, $lockSeed, $utf8)
$held = New-Object IO.FileStream("$runs.lock", [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
try { $r = Run $ps @('-NoProfile', '-File', $cost, '-RunsFile', $runs, '-Id', 'T-A', '-ActualUsd', '7', '-Now', $now, '-NoSend') }
finally { $held.Dispose() }
Check 'cost lock: a held cloud-runs.json.lock gives exit 2 with a lock message and the file unchanged' ($r.Code -eq 2 -and $r.Err -match 'lock' -and [IO.File]::ReadAllText($runs) -ceq $lockSeed) "code=$($r.Code) err=$($r.Err)"
$r = Run $ps @('-NoProfile', '-File', $cost, '-RunsFile', $runs, '-Id', 'T-A', '-ActualUsd', '7', '-Now', $now, '-NoSend')
$saved = Get-Content -LiteralPath $runs -Raw | ConvertFrom-Json
Check 'cost lock: a free lock writes as before' ($r.Code -eq 0 -and $saved.'T-A'.actual_usd -eq 7 -and $saved.'T-A'.status -eq 'launched') $r.Out
# a launcher entry written while the report waits for the lock (after its first read) survives the rewrite
[IO.File]::WriteAllText($runs, $lockSeed, $utf8)
$held = New-Object IO.FileStream("$runs.lock", [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
$sawWait = $false
try {
    $psi = New-Object System.Diagnostics.ProcessStartInfo $ps
    $psi.Arguments = (('-NoProfile', '-File', $cost, '-RunsFile', $runs, '-Id', 'T-A', '-ActualUsd', '8', '-Now', $now, '-NoSend') | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $psi.UseShellExecute = $false; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $outTask = $p.StandardOutput.ReadToEndAsync()
    # the script prints the wait line on stderr after its first read; ReadLine returns $null when it exits without it
    while ($null -ne ($ln = $p.StandardError.ReadLine())) { if ($ln -match 'waiting for the cloud-runs\.json lock') { $sawWait = $true; break } }
    [IO.File]::WriteAllText($runs, '{"T-A":{"status":"launched","url":""},"T-NEW":{"status":"launched","url":""}}', $utf8)
}
finally { $held.Dispose() }
$null = $p.StandardError.ReadToEnd(); $p.WaitForExit(); $null = $outTask.Result
$saved = Get-Content -LiteralPath $runs -Raw | ConvertFrom-Json
Check 'cost lock: an entry added before the lock is released survives (re-read under the lock)' ($sawWait -and $p.ExitCode -eq 0 -and $saved.'T-A'.actual_usd -eq 8 -and $saved.'T-NEW'.status -eq 'launched') "wait=$sawWait code=$($p.ExitCode)"

# --- lint-brief stable prefix ---
$goodBrief = "<!-- template note 2026-10-22 -->`nTask X1: do it`nWorktree: /w`nObiettivo: x`nFile: scripts/a.ps1`nCriteri:`n1. a test fails on the old code`nErroriNoti: nessuna`nTetti: letture 10, turni 10`nStop: when green`nVerifica: scripts/verify.ps1`nTipo: normale"
$badBrief = "Generated 2026-10-22T11:00:00Z run 3f2a9c1e-1111-2222-3333-444455556666`n$goodBrief"
$gb = Join-Path $tmp 'good.md'; $bb = Join-Path $tmp 'bad.md'
[IO.File]::WriteAllText($gb, $goodBrief, $utf8); [IO.File]::WriteAllText($bb, $badBrief, $utf8)
$r = Run $ps @('-NoProfile', '-File', $lint, $gb)
Check 'lint-brief: stable prefix, no warning (a comment date is ignored)' ($r.Code -eq 0 -and $r.Out -match 'BRIEF OK' -and $r.Out -notmatch 'WARN .*prefix') $r.Out
$r = Run $ps @('-NoProfile', '-File', $lint, $bb)
Check 'lint-brief: timestamp/ID before the variable part is a WARN, still BRIEF OK' ($r.Code -eq 0 -and $r.Out -match 'WARN .*prefix' -and $r.Out -match 'BRIEF OK') $r.Out
$full = "Obiettivo: x`nFile: scripts/a.ps1`nCriteri:`n{C}`nErroriNoti: nessuna`nTetti: letture 10, turni 10`nStop: when green`nVerifica: scripts/verify.ps1`nTipo: normale"
$wb = Join-Path $tmp 'wish.md'; $pb = Join-Path $tmp 'proved.md'
[IO.File]::WriteAllText($wb, $full.Replace('{C}', '1. it works well'), $utf8)
[IO.File]::WriteAllText($pb, $full.Replace('{C}', '1. a test fails on the old code and passes now'), $utf8)
$r = Run $ps @('-NoProfile', '-File', $lint, $wb)
Check 'lint-brief: criteria without a proof fail (LINTBRIEF2 supersedes the old warning)' ($r.Code -eq 1 -and $r.Out -match 'Criteri 1: no proof named' -and $r.Out -match 'BRIEF FAIL') $r.Out
$r = Run $ps @('-NoProfile', '-File', $lint, $pb)
Check 'lint-brief: criteria naming a proving test give no such warning' ($r.Code -eq 0 -and $r.Out -notmatch 'proving test' -and $r.Out -match 'BRIEF OK') $r.Out

# --- settings.json wiring ---
$cfg = Get-Content -LiteralPath (Join-Path $root '.claude/settings.json') -Raw | ConvertFrom-Json
$cmds = { param($ev) @($cfg.hooks.$ev | ForEach-Object { $_.hooks } | ForEach-Object { $_.command }) }
$wired = ((Get-Content -LiteralPath (Join-Path $root ".claude/settings.json") -Raw) -match "filter-output")
if (-not $wired) { Write-Output "SKIP settings wiring cases: .claude/settings.json edit pending owner approval (denied in the cloud run)" }
if ($wired) { Check 'settings: filter wired on PostToolUse and PostToolUseFailure for Bash|PowerShell' ((@(& $cmds 'PostToolUse') -match 'filter-output').Count -eq 1 -and (@(& $cmds 'PostToolUseFailure') -match 'filter-output').Count -eq 1 -and ($cfg.hooks.PostToolUseFailure[0].matcher -eq 'Bash|PowerShell')) '' }
if ($wired) { Check 'settings: stop-guard added next to the existing stop-gate' ((@(& $cmds 'Stop') -match 'stop-guard').Count -eq 1 -and (@(& $cmds 'Stop') -match 'stop-gate').Count -eq 1) '' }
Check 'settings: the other hook events are still wired' (@($cfg.hooks.PreToolUse).Count -ge 3 -and @($cfg.hooks.SubagentStop).Count -ge 1 -and @($cfg.hooks.SessionStart).Count -ge 1 -and (@(& $cmds 'PostToolUse') -match 'format-cs').Count -eq 1) ''

Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
Write-Output ("token1-selftest: {0}" -f $(if ($script:bad -eq 0) { 'ALL PASS' } else { "$($script:bad) FAIL" }))
if ($script:bad -gt 0) { exit 1 }
