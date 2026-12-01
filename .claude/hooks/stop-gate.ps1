# Stop hook (HOOK1): a task session must not end while its last verify result is a failure.
# Payload on stdin (JSON): stop_hook_active, transcript_path, cwd. Exit 0 allow, exit 2 block (reason on stderr, the agent keeps working).
# Active only when the git branch of cwd matches ^(task|batch)/ AND the branch differs from -Base (default main) in src/, tests/ or android/
# (merge-base diff, working tree and untracked files included). Otherwise the hook allows.
# Verdict from the transcript JSONL, TAIL ONLY (last 8 MB), parsed line by line: only tool_result text counts, and only when its
# tool_use (matched by id) is PRESENT in the tail, is a Bash/PowerShell call, and its command is ONE plain verify.ps1 / close-task.ps1
# invocation (HOOK1-fix2): no `;`, `&&`, `||`, `|` chaining after it (so `verify.ps1 ...; cat old.log` does not count the cat output);
# allowed around it: a leading `cd <dir> &&` and a trailing `| Select-Object|tail|head ...` / `2>&1`. Orphan results (tool_use cut off the
# tail) and results of tools without a `command` (Grep, Read, Task, MCP) are IGNORED, never accepted: a Grep line `TEST PASS` quoted from an
# old log must not clear a real failure. Markers must START a line of that text. Block when the last 'TEST FAIL (Ns)' is not
# followed by 'TEST PASS' / 'GATE SKIP: ', or a 'BUILD FAIL (Ns)' is not followed by 'BUILD PASS (Ns)' / a test result, or when code
# changed and no pass line exists at all.
# Loop guard: stop_hook_active=true always allows, so a stuck agent costs exactly one extra turn.
# Not a security gate: unreadable or ambiguous input (empty stdin, bad JSON, duplicate keys, missing transcript, git failure,
# oversize payload) ALLOWS (exit 0, logged) because blocking on something the agent cannot repair would trap it.
# One TSV line per decision goes to the log (time, ALLOW|BLOCK, reason code, sanitized branch); transcript text is never logged.
# The block messages never contain the pass/fail marker words (they land in the transcript and would be matched next time).
# Usage error (unknown argument, bad -Base) exits 2. Self-test: stop-gate.selftest.ps1.
# Log: -LogFile, else env RYZHUK_STOPGATE_LOG, else %USERPROFILE%\.claude\tools\sessions\stop-gate.log.
param(
    [string]$Base = 'main',
    [string]$LogFile = '',
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib/common.ps1')
$utf8 = New-Object System.Text.UTF8Encoding($false)
$ReadCap = 8MB
$LogCap = 256KB

function Fail-Usage([string]$why) { [Console]::Error.WriteLine("stop-gate usage error: $why"); exit 2 }
if ($Rest -and $Rest.Count -gt 0) { Fail-Usage "unknown argument: $($Rest[0])" }
if ($Base -notmatch '^[A-Za-z0-9][A-Za-z0-9._/-]{0,100}$') { Fail-Usage '-Base must be a plain branch name' }

if (-not $LogFile) { $LogFile = $env:RYZHUK_STOPGATE_LOG }
if (-not $LogFile -and $env:USERPROFILE) { $LogFile = Join-Path $env:USERPROFILE '.claude\tools\sessions\stop-gate.log' }

function Write-Decision([string]$verdict, [string]$reason, [string]$branch = '') {
    $b = if ($branch) { [regex]::Replace($branch, '[^\w./-]', '_') } else { '-' }
    if ($b.Length -gt 60) { $b = $b.Substring(0, 60) }
    Write-HookLog -File $LogFile -Fields @($verdict, $reason, $b)
}

function Allow([string]$reason, [string]$branch = '') { Write-Decision 'ALLOW' $reason $branch; exit 0 }

function Invoke-Git([string]$cwd, [string[]]$gitArgs) {
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $o = & git -C $cwd -c core.quotepath=false @gitArgs 2>$null
        $code = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $old }
    [pscustomobject]@{ Code = $code; Out = @($o | ForEach-Object { [string]$_ }) }
}

$branch = ''
try {
    # stdin as UTF-8 bytes, capped (a huge payload must not exhaust memory)
    $stdin = [Console]::OpenStandardInput()
    $ms = New-Object IO.MemoryStream
    $buf = New-Object byte[] 65536
    while (($n = $stdin.Read($buf, 0, $buf.Length)) -gt 0) {
        $ms.Write($buf, 0, $n)
        if ($ms.Length -gt $ReadCap) { Allow 'payload-over-cap' }
    }
    $raw = $utf8.GetString($ms.ToArray()).TrimStart([char]0xFEFF)
    if (-not $raw.Trim()) { Allow 'empty-stdin' }
    # A repeated key is ambiguous (which one wins differs per parser): allow.
    foreach ($k in 'stop_hook_active', 'transcript_path', 'cwd') {
        if (([regex]::Matches($raw, '(?<!\\)"' + $k + '"\s*:')).Count -gt 1) { Allow 'duplicate-key' }
    }
    $payload = $raw | ConvertFrom-Json
    if ($payload -isnot [pscustomobject]) { Allow 'not-an-object' }

    if (Test-LoopGuard $payload) { Allow 'loop-guard' }

    $cwd = $payload.cwd
    if ($cwd -isnot [string] -or -not $cwd -or $cwd.Contains([char]0)) { Allow 'no-cwd' }
    if (-not (Test-Path -LiteralPath $cwd -PathType Container)) { Allow 'cwd-missing' }

    $br = Invoke-Git $cwd @('branch', '--show-current')
    if ($br.Code -ne 0 -or $br.Out.Count -lt 1) { Allow 'no-branch' }
    $branch = $br.Out[0].Trim()
    if ($branch -notmatch '^(task|batch)/') { Allow 'not-task-branch' $branch }

    $mb = Invoke-Git $cwd @('merge-base', $Base, 'HEAD')
    if ($mb.Code -ne 0 -or $mb.Out.Count -lt 1 -or $mb.Out[0].Trim() -notmatch '^[0-9a-f]{7,64}$') { Allow 'no-merge-base' $branch }
    $names = @()
    $d = Invoke-Git $cwd @('diff', '--name-only', $mb.Out[0].Trim())
    if ($d.Code -ne 0) { Allow 'git-diff-failed' $branch }
    $names += $d.Out
    $u = Invoke-Git $cwd @('ls-files', '--others', '--exclude-standard')
    if ($u.Code -eq 0) { $names += $u.Out }
    $codeChanged = @($names | Where-Object { $_ -match '^"?(src|tests|android)/' }).Count -gt 0
    if (-not $codeChanged) { Allow 'no-code-change' $branch }

    $tp = $payload.transcript_path
    if ($tp -isnot [string] -or -not $tp -or $tp.Contains([char]0)) { Allow 'no-transcript-path' $branch }
    if (-not (Test-Path -LiteralPath $tp -PathType Leaf)) { Allow 'transcript-missing' $branch }

    # Tail only: the newest 8 MB hold the newest verify result; the cut may split a character (harmless).
    $fs = New-Object IO.FileStream($tp, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::ReadWrite)
    try {
        $len = $fs.Length
        $start = [Math]::Max([long]0, $len - $ReadCap)
        $null = $fs.Seek($start, [IO.SeekOrigin]::Begin)
        $tb = New-Object byte[] ($len - $start)
        $got = 0
        while ($got -lt $tb.Length) {
            $r = $fs.Read($tb, $got, $tb.Length - $got)
            if ($r -le 0) { break }
            $got += $r
        }
    }
    finally { $fs.Dispose() }
    $text = $utf8.GetString($tb, 0, $got).TrimStart([char]0xFEFF)

    # Parse the JSONL tail line by line. Only tool_result text counts, and only when its tool_use (matched by id) is in the tail and is a
    # Bash/PowerShell call that is a single verify.ps1 / close-task.ps1 invocation (see the header). Markers must start a line of the
    # result text. Unparseable lines are skipped.
    $runner = '(?i)^\s*(?:(?:powershell|pwsh)(?:\.exe)?\s+(?:-\S+\s+)*?-File\s+)?["'']?(?:[^\s"'']*[\\/])?(?:verify|close-task)\.ps1["'']?(?:\s|$)'
    function Test-SingleVerify([string]$cmd) {
        $c = [regex]::Replace($cmd.Trim(), '\s*(?<!\|)\|(?!\|)\s*(?:(?:Select-Object|select)\s+-(?:Last|First)\s+\d+|tail\s+-n\s*\d+|tail\s+-\d+|head\s+-n\s*\d+|head\s+-\d+)\s*$', '', 'IgnoreCase')
        $c = [regex]::Replace($c, '\s2>&1\s*$', '')
        $c = [regex]::Replace($c, '^(?:(?:cd|Set-Location|pushd)\s+(?:"[^"]*"|''[^'']*''|[^\s;&|"''`$()]+)\s*(?:&&|;)\s*)', '', 'IgnoreCase')
        if ($c -match '[;&|\r\n]') { return $false }
        return ($c -match $runner)
    }
    $markerRx = '(?m)^(TEST FAIL \(\d+s\)|BUILD FAIL \(\d+s\)|BUILD PASS \(\d+s\)|TEST PASS|GATE SKIP: )'
    $cmds = @{}
    $buildFailed = $false; $testFailed = $false; $passSeen = $false
    foreach ($ln in ($text -split '\r?\n')) {
        if ($ln.IndexOf('tool_use', [StringComparison]::Ordinal) -lt 0 -and $ln.IndexOf('tool_result', [StringComparison]::Ordinal) -lt 0) { continue }
        $o = $null
        try { $o = $ln | ConvertFrom-Json } catch { continue }
        if ($o -isnot [pscustomobject] -or $o.message -isnot [pscustomobject]) { continue }
        $blocks = $o.message.content
        if ($blocks -isnot [System.Collections.IEnumerable] -or $blocks -is [string]) { continue }
        foreach ($b in $blocks) {
            if ($b -isnot [pscustomobject]) { continue }
            if ($b.type -eq 'tool_use') {
                # Remember only Bash/PowerShell calls with a string command that is ONE plain verify/close-task invocation.
                if ($b.id -is [string] -and ($b.name -eq 'Bash' -or $b.name -eq 'PowerShell') -and $b.input -is [pscustomobject] -and $b.input.command -is [string] -and (Test-SingleVerify $b.input.command)) {
                    $cmds[$b.id] = $true
                }
                continue
            }
            if ($b.type -ne 'tool_result') { continue }
            # Orphan results (no remembered verify call in the tail: Grep/Read/Task/MCP, other commands, cut-off calls) are ignored.
            if ($b.tool_use_id -isnot [string] -or -not $cmds.ContainsKey($b.tool_use_id)) { continue }
            $rt = ''
            if ($b.content -is [string]) { $rt = $b.content }
            elseif ($b.content -is [System.Collections.IEnumerable]) {
                $rt = (@($b.content | ForEach-Object { if ($_ -is [string]) { $_ } elseif ($_ -is [pscustomobject] -and $_.text -is [string]) { $_.text } }) -join "`n")
            }
            foreach ($m in [regex]::Matches($rt, $markerRx)) {
                switch -Regex ($m.Groups[1].Value) {
                    '^BUILD FAIL' { $buildFailed = $true }
                    '^BUILD PASS' { $buildFailed = $false }
                    '^TEST FAIL' { $testFailed = $true; $buildFailed = $false }
                    default { $testFailed = $false; $buildFailed = $false; $passSeen = $true }
                }
            }
        }
    }

    if ($buildFailed -or $testFailed) {
        Write-Decision 'BLOCK' 'last-verify-failed' $branch
        [Console]::Error.WriteLine('Blocked: the last verify result in this session is a failure and no passing verify run came after it. Fix the cause and rerun scripts/verify.ps1 (-Stage fast -NoRestore while working), or state in the report that the task is NOT done and why.')
        exit 2
    }
    if (-not $passSeen) {
        Write-Decision 'BLOCK' 'code-changed-never-verified' $branch
        [Console]::Error.WriteLine('Blocked: src/, tests/ or android/ changed on this task branch but no passing verify run is visible in this session. Run scripts/verify.ps1 (-Stage fast -NoRestore while working) before closing, or state in the report that it was NOT run.')
        exit 2
    }
    Allow 'verify-ok' $branch
}
catch {
    Allow 'error-fail-open' $branch
}
