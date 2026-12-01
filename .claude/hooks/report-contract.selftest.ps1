# Self-test for report-contract.ps1 (ORCH-N2): feeds SubagentStop payloads to the hook. Logs go to files under %TEMP%
# (hook parameter -LogFile or env RYZHUK_REPORT_LOG); the real report log is never touched.
# Prints PASS/FAIL per case, exit 1 on any FAIL.
$hook = Join-Path $PSScriptRoot 'report-contract.ps1'
$tmp = Join-Path ([IO.Path]::GetTempPath()) ("ryzhuk-report-contract-selftest-{0}" -f [Guid]::NewGuid().ToString('N').Substring(0, 8))
$script:bad = 0
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Check([string]$name, [bool]$ok, [string]$detail = '') {
    if (-not $ok) { $script:bad++ }
    Write-Output ("{0} {1}{2}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $name, $(if (-not $ok -and $detail) { " -- $detail" } else { '' }))
}
# $hookArgs: extra command-line text; $env: optional env var to set for the child (name=value)
function Run([string]$raw, [string]$hookArgs = '', [string]$envName = '', [string]$envValue = '', [byte[]]$rawBytes = $null) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo 'powershell', ("-NoProfile -File `"$hook`" $hookArgs")
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardError = $true
    $psi.RedirectStandardOutput = $true
    $psi.StandardErrorEncoding = $utf8
    if ($envName) { $psi.EnvironmentVariables[$envName] = $envValue }
    $proc = [System.Diagnostics.Process]::Start($psi)
    [byte[]]$bytes = $utf8.GetBytes($raw)
    if ($null -ne $rawBytes) { $bytes = $rawBytes }
    try { if ($bytes.Length -gt 0) { $proc.StandardInput.BaseStream.Write($bytes, 0, $bytes.Length) } } catch { } finally { $proc.StandardInput.Close() }
    $err = $proc.StandardError.ReadToEnd()
    $null = $proc.StandardOutput.ReadToEnd()
    $proc.WaitForExit()
    [pscustomobject]@{ Code = $proc.ExitCode; Text = $err.Trim() }
}
function Lines([int]$n, [string]$sep = "`n") { ((1..$n) | ForEach-Object { "line $_" }) -join $sep }
function Payload([string]$msg, $active = $false, [string]$type = 'implementatore-script') {
    @{ hook_event_name = 'SubagentStop'; session_id = 's1'; agent_id = 'a1'; agent_type = $type; stop_hook_active = $active; last_assistant_message = $msg } | ConvertTo-Json -Compress
}
$log = Join-Path $tmp 'log dir\report.log'
function Go([string]$raw) { Run $raw "-LogFile `"$log`"" }

try {
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $log) | Out-Null
    $accent = 'rapporto ' + [char]0xE8 + [char]0x2615

    # --- the contract
    $r = Go (Payload (Lines 15))
    Check 'allow: 15 lines' ($r.Code -eq 0 -and -not $r.Text) "exit=$($r.Code) $($r.Text)"
    $r = Go (Payload (Lines 16))
    Check 'block: 16 lines (exit 2)' ($r.Code -eq 2) "exit=$($r.Code) $($r.Text)"
    Check 'message names the limit, the count and asks for a shorter report' ($r.Text -match '15' -and $r.Text -match '16' -and $r.Text -match '(?i)shorter' -and $r.Text -match '(?i)resend') $r.Text
    Check 'message is at most 4 lines' (@($r.Text -split "`n").Count -le 4) $r.Text
    $r = Go (Payload ((Lines 15) + ("`n`n   `n" * 10) + "`n"))
    Check 'allow: blank lines do not count (15 text + many blank)' ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"
    $r = Go (Payload (Lines 16 "`r`n"))
    Check 'block: 16 CRLF lines' ($r.Code -eq 2)
    $r = Go (Payload (Lines 15 "`r`n"))
    Check 'allow: 15 CRLF lines' ($r.Code -eq 0)
    $r = Go (Payload (Lines 16 "`r"))
    Check 'block: 16 lines separated by lone CR' ($r.Code -eq 2)
    $r = Go (Payload ((Lines 15 "`n") + "`n$accent"))
    Check 'block: 16 lines with non-ASCII text' ($r.Code -eq 2)
    $r = Go (Payload (((1..16) | ForEach-Object { "$accent $_" }) -join "`n") $false ($accent + ' agent'))
    Check 'block: non-ASCII agent type and lines' ($r.Code -eq 2)
    $r = Go (Payload ((Lines 15) + "`n" + [char]0 + 'tail'))
    Check 'block: NUL inside the 16th line' ($r.Code -eq 2)
    $r = Go (Payload ('x' * 1MB))
    Check 'allow: one very long line (1 MB) is one line' ($r.Code -eq 0) "exit=$($r.Code) $($r.Text)"

    # --- loop guard
    $r = Go (Payload (Lines 60) $true)
    Check 'allow: stop_hook_active true never blocks again' ($r.Code -eq 0 -and -not $r.Text) "exit=$($r.Code) $($r.Text)"
    $r = Go ((Payload (Lines 60)).Replace('"stop_hook_active":false', '"stop_hook_active":"true"'))
    Check 'allow: stop_hook_active as string "true"' ($r.Code -eq 0)
    $r = Go ((Payload (Lines 60)).Replace('"stop_hook_active":false', '"stop_hook_active":"yes"'))
    Check 'block: stop_hook_active with an unrecognised value is not treated as active' ($r.Code -eq 2)
    $noActive = @{ hook_event_name = 'SubagentStop'; agent_type = 'x'; last_assistant_message = (Lines 30) } | ConvertTo-Json -Compress
    Check 'block: stop_hook_active absent' ((Go $noActive).Code -eq 2)

    # --- unreadable / hostile input: this hook is a quality nudge, not a security gate; unreadable input must not trap the agent
    Check 'allow (skip): empty stdin' ((Go '').Code -eq 0)
    Check 'allow (skip): garbage stdin' ((Go 'not json {').Code -eq 0)
    Check 'allow (skip): JSON array instead of object' ((Go '[1,2,3]').Code -eq 0)
    Check 'allow: no last_assistant_message' ((Go '{"hook_event_name":"SubagentStop"}').Code -eq 0)
    Check 'allow: last_assistant_message is null' ((Go '{"last_assistant_message":null}').Code -eq 0)
    Check 'allow (skip): last_assistant_message is an object' ((Go '{"last_assistant_message":{"a":1}}').Code -eq 0)
    $dup = '{"stop_hook_active":false,"stop_hook_active":true,"last_assistant_message":"' + ((Lines 30) -replace "`n", '\n') + '"}'
    Check 'allow (skip): duplicate stop_hook_active key is ambiguous' ((Go $dup).Code -eq 0)
    $dup2 = '{"last_assistant_message":"a","last_assistant_message":"' + ((Lines 30) -replace "`n", '\n') + '"}'
    Check 'allow (skip): duplicate last_assistant_message key is ambiguous' ((Go $dup2).Code -eq 0)
    $embedded = @{ stop_hook_active = $false; last_assistant_message = ('"stop_hook_active": true' + "`n" + (Lines 20)) } | ConvertTo-Json -Compress
    Check 'block: key text quoted inside the report is not a duplicate key' ((Go $embedded).Code -eq 2)
    $okJson = Payload (Lines 16)
    Check 'block: BOM + CRLF-wrapped JSON still parsed' ((Go ([string][char]0xFEFF + "`r`n" + $okJson + "`r`n")).Code -eq 2)
    Check 'block: invalid UTF-8 byte in the report' ((Run '' "-LogFile `"$log`"" '' '' ([byte[]]([Text.Encoding]::UTF8.GetBytes('{"last_assistant_message":"' + ((Lines 20) -replace "`n", '\n') + '","x":"')) + [byte[]](0xFF, 0xFE) + [byte[]](0x22, 0x7D))).Code -eq 2)
    $big = '{"last_assistant_message":"' + ('x\n' * 5MB) + '"}'
    $rb = Go $big
    Check 'block: oversize payload (10 MB, over the read cap)' ($rb.Code -eq 2) "exit=$($rb.Code) $($rb.Text)"

    # --- arguments
    Check 'usage: -MaxLines 0 -> exit 2' ((Run (Payload (Lines 3)) "-MaxLines 0 -LogFile `"$log`"").Code -eq 2)
    Check 'usage: -MaxLines abc -> exit 2' ((Run (Payload (Lines 3)) "-MaxLines abc -LogFile `"$log`"").Code -eq 2)
    Check 'usage: unknown argument -> exit 2' ((Run (Payload (Lines 3)) "--bogus").Code -eq 2)
    Check 'custom -MaxLines 3: 4 lines blocked' ((Run (Payload (Lines 4)) "-MaxLines 3 -LogFile `"$log`"").Code -eq 2)
    Check 'custom -MaxLines 3: 3 lines allowed' ((Run (Payload (Lines 3)) "-MaxLines 3 -LogFile `"$log`"").Code -eq 0)

    # --- log (measure compliance): one TSV line per decision, injection-safe, never changes the verdict
    $txt = [IO.File]::ReadAllText($log, $utf8)
    Check 'log: has OK and BLOCK and SKIP lines' ($txt -match "`tOK`t" -and $txt -match "`tBLOCK`t" -and $txt -match "`tSKIP`t")
    Check 'log: no BOM, UTF-8 non-ASCII agent type preserved' ((([IO.File]::ReadAllBytes($log))[0] -ne 0xEF) -and $txt.Contains($accent))
    $null = Go (Payload (Lines 16) $false ("evil`nFAKE`tBLOCK`t99`t" + [char]7))
    $after = [IO.File]::ReadAllText($log, $utf8)
    Check 'log: newline/tab/control chars in agent_type cannot forge a log line' (-not ($after -match "(?m)^FAKE") -and -not $after.Contains([string][char]7))
    $lineCounts = @($after -split "`r?`n" | Where-Object { $_ } | ForEach-Object { ($_ -split "`t").Count })
    Check 'log: every line has the same 5 fields' (($lineCounts | Where-Object { $_ -ne 5 }).Count -eq 0) ($lineCounts -join ',')
    # log unwritable (path is a directory): verdict unchanged
    $dirAsLog = Join-Path $tmp 'a-dir'
    New-Item -ItemType Directory -Force -Path $dirAsLog | Out-Null
    Check 'unwritable log does not change the verdict (block)' ((Run (Payload (Lines 20)) "-LogFile `"$dirAsLog`"").Code -eq 2)
    Check 'unwritable log does not change the verdict (allow)' ((Run (Payload (Lines 5)) "-LogFile `"$dirAsLog`"").Code -eq 0)
    # rotation
    $rot = Join-Path $tmp 'rot.log'
    [IO.File]::WriteAllText($rot, ('x' * 300000), $utf8)
    $null = Run (Payload (Lines 5)) "-LogFile `"$rot`""
    Check 'log: oversize log rotated to .1' ((Test-Path -LiteralPath ($rot + '.1')) -and (Get-Item -LiteralPath $rot).Length -lt 1000)

    # --- production default invocation (no parameters); the log location comes from the env override
    $envLog = Join-Path $tmp 'env.log'
    $pd = Run (Payload (Lines 16)) '' 'RYZHUK_REPORT_LOG' $envLog
    Check 'default invocation: 16 lines blocked' ($pd.Code -eq 2) "exit=$($pd.Code) $($pd.Text)"
    $pa = Run (Payload (Lines 10)) '' 'RYZHUK_REPORT_LOG' $envLog
    Check 'default invocation: 10 lines allowed' ($pa.Code -eq 0) "exit=$($pa.Code) $($pa.Text)"
    Check 'default invocation: env log override used' ((Test-Path -LiteralPath $envLog) -and ([IO.File]::ReadAllText($envLog, $utf8) -match "`tBLOCK`t16"))

    # --- wiring in .claude/settings.json (checked-in) and the Telegram notifier kept in user settings
    $repoRoot = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
    $cfg = [IO.File]::ReadAllText((Join-Path $repoRoot '.claude\settings.json'), $utf8) | ConvertFrom-Json
    $subs = @($cfg.hooks.SubagentStop)
    $cmds = @($subs | ForEach-Object { $_.hooks } | ForEach-Object { $_.command })
    Check 'settings.json: SubagentStop runs report-contract.ps1 via CLAUDE_PROJECT_DIR' (@($cmds | Where-Object { $_ -match 'CLAUDE_PROJECT_DIR.*report-contract\.ps1' }).Count -eq 1) ($cmds -join ' | ')
    Check 'settings.json: the other hook events are still wired' (@($cfg.hooks.PreToolUse).Count -ge 3 -and @($cfg.hooks.PostToolUse).Count -ge 1)
    $userSettings = Join-Path $env:USERPROFILE '.claude\settings.json'
    if (Test-Path -LiteralPath $userSettings) {
        $u = [IO.File]::ReadAllText($userSettings, $utf8)
        Check 'user settings: Telegram SubagentStop notifier (hook.py) still present' ($u -match '"SubagentStop"' -and $u -match 'tg-panel\\\\hook\.py')
    }
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($script:bad -gt 0) { Write-Output "SELFTEST FAIL ($($script:bad))"; exit 1 }
Write-Output 'SELFTEST OK'
exit 0
