# SubagentStop hook (ORCH-N2): enforces the agent report contract "final report is at most 15 lines".
# A longer report is refused once (exit 2, feedback on stderr) so the subagent resends a shorter one.
# Loop guard: when the payload says stop_hook_active (the subagent is already continuing because of a stop hook) the
# hook always allows, so a stubborn agent costs exactly one extra turn. Blank lines do not count.
# Not a security gate: unreadable or ambiguous input (empty stdin, bad JSON, duplicate keys, non-string message) is
# SKIPPED (exit 0, logged) because blocking on a payload the agent did not write would trap it with no way out.
# An input over the read cap is treated as an over-long report and refused (the loop guard still applies).
# One TSV line per decision goes to the log (time, agent_type, OK|BLOCK|SKIP, line count, limit), never report text.
# The Telegram notifier SubagentStop hook lives in the user settings and runs independently of this one.
# Exit codes: 0 allow/skip, 2 block (or usage error). Self-test: report-contract.selftest.ps1.
# Log: -LogFile, else env RYZHUK_REPORT_LOG, else %USERPROFILE%\.claude\tools\sessions\report-contract.log.
param(
    [string]$MaxLines = '15',
    [string]$LogFile = '',
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib/common.ps1')
$utf8 = New-Object System.Text.UTF8Encoding($false)
$ReadCap = 8MB
$LogCap = 256KB

function Fail-Usage([string]$why) { [Console]::Error.WriteLine("report-contract usage error: $why"); exit 2 }
$max = 0
if ($Rest -and $Rest.Count -gt 0) { Fail-Usage "unknown argument: $($Rest[0])" }
if (-not [int]::TryParse($MaxLines, [ref]$max) -or $max -lt 1 -or $max -gt 1000) { Fail-Usage '-MaxLines must be an integer 1..1000' }

if (-not $LogFile) { $LogFile = $env:RYZHUK_REPORT_LOG }
if (-not $LogFile -and $env:USERPROFILE) { $LogFile = Join-Path $env:USERPROFILE '.claude\tools\sessions\report-contract.log' }

function Write-Decision([string]$agentType, [string]$verdict, $lines) {
    $t = if ($agentType) { $agentType } else { '-' }
    $t = ([regex]::Replace($t, '[\x00-\x1F\x7F]', '_'))
    if ($t.Length -gt 60) { $t = $t.Substring(0, 60) }
    Write-HookLog -File $LogFile -Fields @($t, $verdict, $lines, $max)
}

function Block([string]$agentType, $count, [string]$what) {
    Write-Decision $agentType 'BLOCK' $count
    [Console]::Error.WriteLine("Report too long: $what, the limit is $max. Resend a shorter final report: at most $max lines, no code, details in a file.")
    [Console]::Error.WriteLine('Keep: files changed, RECURRING-FINDINGS ticks, self-test summary, per criterion the red-first case or file:line (else UNVERIFIED), risks.')
    exit 2
}

$agentType = ''
try {
    # Read stdin as UTF-8 bytes, capped (a huge payload must not exhaust memory).
    $stdin = [Console]::OpenStandardInput()
    $ms = New-Object IO.MemoryStream
    $buf = New-Object byte[] 65536
    $over = $false
    while (($n = $stdin.Read($buf, 0, $buf.Length)) -gt 0) {
        $ms.Write($buf, 0, $n)
        if ($ms.Length -gt $ReadCap) { $over = $true; break }
    }
    if ($over) { Block '' '>8MB' "the payload is over the $([int]($ReadCap / 1MB)) MB read cap" }

    $raw = $utf8.GetString($ms.ToArray()).TrimStart([char]0xFEFF)
    if (-not $raw.Trim()) { Write-Decision '' 'SKIP' '-'; exit 0 }
    # A repeated key is ambiguous (which one wins differs per parser): skip. An escaped \"key\" inside report text does not count.
    foreach ($k in 'stop_hook_active', 'last_assistant_message') {
        if (([regex]::Matches($raw, '(?<!\\)"' + $k + '"\s*:')).Count -gt 1) { Write-Decision '' 'SKIP' '-'; exit 0 }
    }
    $payload = $raw | ConvertFrom-Json
    if ($payload -isnot [pscustomobject]) { Write-Decision '' 'SKIP' '-'; exit 0 }
    if ($payload.agent_type -is [string]) { $agentType = $payload.agent_type }

    if (Test-LoopGuard $payload) { Write-Decision $agentType 'OK' 'loop-guard'; exit 0 }

    $msg = $payload.last_assistant_message
    if ($null -eq $msg) { Write-Decision $agentType 'OK' 0; exit 0 }
    if ($msg -isnot [string]) { Write-Decision $agentType 'SKIP' '-'; exit 0 }

    $norm = $msg -replace "`r`n?", "`n"
    $count = ([regex]::Matches($norm, '(?m)^[^\S\n]*\S')).Count
    if ($count -gt $max) { Block $agentType $count "$count non-blank lines" }
    Write-Decision $agentType 'OK' $count
    exit 0
}
catch {
    Write-Decision $agentType 'SKIP' '-'
    exit 0
}
