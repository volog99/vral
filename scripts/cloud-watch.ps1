# cloud-watch.ps1 (CLOUDWATCH1, zero AI, read-only): classify every "launched" cloud run from the runs file,
# the notification inbox and the task branches, so a BLOCKED, silent or late run is seen at once.
# Usage: powershell -NoProfile -File scripts/cloud-watch.ps1 -RunsFile <cloud-runs.json> -InboxFile <inbox.txt>
#        [-Heads <file with "<sha> refs/heads/task/<ID>" lines>] [-Now <ISO UTC>] [-AckMinutes 10] [-LateMinutes 120]
# Without -Heads it runs `git ls-remote origin refs/heads/task/*` in the current directory (the only network call).
# Output: one line per run "<ID> <STATE> <detail>". States: BLOCKED, NOACK, LATE, NOBRANCH (alerts); PENDING, STARTED, WORKING, DONE.
# A DONE line ends with " next: stato.py cloud-end <ID> --usd <USD>" (the slot to close; <USD> is a literal placeholder). Last line: "SUMMARY alerts=<n> done=<m> working=<k>"
# (working counts the WORKING state only). CLOUDWATCH2.
# Exit: 2 usage error or unreadable/malformed input (fail closed, wins); else 1 at least one alert; else 3 at least one DONE
# (slot to close); else 0.
# Inbox: a message counts only by its anchored header ("[cloud] KIND ID HH:MMZ" or "<icon> <b>LABEL</b> (middle dot) <code>ID</code> (middle dot) HH:MMZ"),
# (plus the tag-stripped plain resend, for BLOCCATA/BLOCCO only), never by a keyword inside body text, and only if its
# time falls between the run's since minute and -Now. HH:MMZ has no date and is mapped into the 24 h before -Now, so a
# same-ID launch on an earlier day can alias; a dated YYYY-MM-DDTHH:MMZ header is exact. A BLOCKED wins over a later REPORT.
param(
    [string]$RunsFile,
    [string]$InboxFile,
    [string]$Heads,
    [string]$Now,
    [string]$AckMinutes = '10',
    [string]$LateMinutes = '120',
    [Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest
)
$ErrorActionPreference = 'Stop'
$MaxBytes = 2MB
$inv = [Globalization.CultureInfo]::InvariantCulture

function Fail([string]$why) { [Console]::Error.WriteLine("cloud-watch: " + (Clean $why)); exit 2 }

function Read-Text([string]$path, [string]$what) {
    if ($path -eq '') { Fail "missing -$what" }
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { Fail "$what not readable: $path" }
    $len = (Get-Item -LiteralPath $path).Length
    if ($len -gt $MaxBytes) { Fail "$what too large ($len bytes)" }
    $bytes = [IO.File]::ReadAllBytes($path)
    if ([Array]::IndexOf($bytes, [byte]0) -ge 0) { Fail "$what contains NUL" }
    $text = (New-Object Text.UTF8Encoding($false, $true)).GetString($bytes)
    if ($text.Length -gt 0 -and $text[0] -eq [char]0xFEFF) { $text = $text.Substring(1) }
    return $text
}

function Parse-Utc($value, [string]$what) {
    if ($value -is [DateTime]) {
        # pwsh 7 ConvertFrom-Json turns a zone-less ISO string into an Unspecified DateTime: it is UTC, not local
        if ($value.Kind -eq [DateTimeKind]::Unspecified) { return [DateTime]::SpecifyKind($value, [DateTimeKind]::Utc) }
        return $value.ToUniversalTime()
    }
    $d = [DateTime]::MinValue
    $styles = [Globalization.DateTimeStyles]::AdjustToUniversal -bor [Globalization.DateTimeStyles]::AssumeUniversal
    if (-not [DateTime]::TryParse([string]$value, $inv, $styles, [ref]$d)) { Fail "$what is not an ISO UTC time: $value" }
    return $d
}

function Parse-Minutes([string]$value, [string]$what) {
    $n = 0
    if (-not [int]::TryParse($value, [Globalization.NumberStyles]::None, $inv, [ref]$n)) { Fail "-$what must be a whole number >= 0" }
    return $n
}

function Clean([string]$s) {
    $s = [regex]::Replace($s, '[\p{Cc}\p{Cf}]', ' ')
    $s = [regex]::Replace($s, '\s+', ' ').Trim()
    if ($s.Length -gt 120) { $s = $s.Substring(0, 120) }
    return $s
}

try {
    if ($Rest -and $Rest.Count -gt 0) { Fail "unknown argument: $($Rest[0])" }
    $ackMin = Parse-Minutes $AckMinutes 'AckMinutes'
    $lateMin = Parse-Minutes $LateMinutes 'LateMinutes'
    if ($Now -eq '') { $nowUtc = [DateTime]::UtcNow } else { $nowUtc = Parse-Utc $Now '-Now' }

    $runsText = Read-Text $RunsFile 'RunsFile'
    $inboxText = Read-Text $InboxFile 'InboxFile'
    try { $runs = $runsText | ConvertFrom-Json } catch { Fail 'RunsFile is not valid JSON' }
    if (-not ($runs -is [Management.Automation.PSCustomObject])) { Fail 'RunsFile must be a JSON object keyed by task ID' }

    # task branches: from the -Heads file (offline) or git ls-remote
    if ($Heads -ne '') {
        $headLines = (Read-Text $Heads 'Heads') -split "`r?`n"
    }
    else {
        $ErrorActionPreference = 'Continue'
        $headLines = @(& git ls-remote origin 'refs/heads/task/*' 2>$null)
        $code = $LASTEXITCODE
        $ErrorActionPreference = 'Stop'
        if ($code -ne 0) { Fail "git ls-remote failed (exit $code)" }
    }
    $branches = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($l in $headLines) {
        $m = [regex]::Match([string]$l, '^[0-9a-f]{40,64}\s+refs/heads/task/(\S+)\s*$')
        if ($m.Success) { [void]$branches.Add($m.Groups[1].Value) }
    }

    # inbox: one message per line; only the anchored headers written by cloud-notify.sh / cloud-notify-format.py count
    # (body text, split continuation parts and INFO lines that merely mention ACK/REPORT are ignored)
    $kinds = @{ 'ACK' = 'ACK'; 'AVVIATA' = 'ACK'; 'BLOCKED' = 'BLOCKED'; 'BLOCCATA' = 'BLOCKED'; 'BLOCCO' = 'BLOCKED'; 'REPORT' = 'REPORT'; 'RAPPORTO' = 'REPORT' }
    # the middle dot is built from its code point: this file must stay ASCII (5.1 reads a BOM-less script as ANSI)
    $sep = '\s+' + [regex]::Escape([string][char]0x00B7) + '\s+'
    # time: HH:MMZ (cloud-notify.sh today) or YYYY-MM-DDTHH:MMZ (dated, exact; accepted for a dated writer)
    $idRx = '([A-Za-z0-9._-]{1,64})'; $timeRx = '(?:([0-9]{4}-[0-9]{2}-[0-9]{2})T)?([0-2][0-9]):([0-5][0-9])Z(?:\s+(.*))?$'
    $headers = @(
        ('^\[cloud\]\s+(ACK|BLOCKED|REPORT)\s+' + $idRx + '\s+' + $timeRx),
        ('^\S{1,8}\s+<b>(AVVIATA|BLOCCATA|BLOCCO|RAPPORTO)</b>' + $sep + '<code>' + $idRx + '</code>' + $sep + $timeRx),
        # cloud-notify.sh resends a rejected HTML message as tag-stripped text: accepted for the alert-raising kinds only
        ('^\S{1,8}\s+(BLOCCATA|BLOCCO)' + $sep + $idRx + $sep + $timeRx))
    $messages = New-Object 'System.Collections.Generic.List[object]'
    foreach ($raw in ($inboxText -split "`r?`n")) {
        $m = $null
        foreach ($h in $headers) { $m = [regex]::Match($raw, $h); if ($m.Success) { break } }
        if (-not $m.Success) { continue }
        $hh = [int]$m.Groups[4].Value
        if ($hh -gt 23) { continue }
        if ($m.Groups[3].Success) {
            $day = [DateTime]::MinValue
            if (-not [DateTime]::TryParseExact($m.Groups[3].Value, 'yyyy-MM-dd', $inv, [Globalization.DateTimeStyles]::AssumeUniversal -bor [Globalization.DateTimeStyles]::AdjustToUniversal, [ref]$day)) { continue }
            $at = $day.Date.AddHours($hh).AddMinutes([int]$m.Groups[5].Value)
        }
        else {
            # HH:MM without a date: the latest such minute not after -Now (a same-ID launch on an earlier day can alias)
            $at = $nowUtc.Date.AddHours($hh).AddMinutes([int]$m.Groups[5].Value)
            if ($at -gt $nowUtc) { $at = $at.AddDays(-1) }
        }
        $body = [regex]::Replace($m.Groups[6].Value, '<[^>]*>', ' ')
        $body = $body.Replace('&lt;', '<').Replace('&gt;', '>').Replace('&quot;', '"').Replace('&amp;', '&')
        $body = [regex]::Replace((Clean $body), '^(?:[^A-Za-z0-9\s]+\s*)+', '')
        $messages.Add(@{ Kind = $kinds[$m.Groups[1].Value]; Id = $m.Groups[2].Value; At = $at; Reason = $body })
    }

    $alerts = 0; $done = 0; $working = 0
    $ids = @($runs.PSObject.Properties | ForEach-Object { $_.Name })
    [Array]::Sort($ids, [StringComparer]::Ordinal)
    foreach ($id in $ids) {
        # same as stato.py CLOUD_ID_RE: the DONE hint echoes the ID (\z: no trailing newline, no leading dash)
        if ($id -cnotmatch '\A[A-Za-z0-9][A-Za-z0-9_-]{0,31}\z') { Fail 'RunsFile has an invalid task ID' }
        $run = $runs.$id
        if (-not ($run -is [Management.Automation.PSCustomObject])) { Fail "run $id is not an object" }
        if ([string]$run.status -cne 'launched') { continue }
        if ($null -eq $run.since -or [string]$run.since -eq '') { Fail "run $id has no since" }
        $since = Parse-Utc $run.since "since of $id"
        if ($since -gt $nowUtc.AddMinutes(5)) { Fail "since of $id is in the future" }
        $age = [int][Math]::Floor(($nowUtc - $since).TotalMinutes)
        # messages of this launch only: header minute at or after the since minute (seconds are not in the header)
        $sinceMinute = $since.AddTicks(-($since.Ticks % [TimeSpan]::TicksPerMinute))
        $msg = @{ ACK = $false; REPORT = $false; BLOCKED = $null }
        foreach ($x in $messages) {
            if ($x.Id -cne $id -or $x.At -lt $sinceMinute -or $x.At -gt $nowUtc.AddMinutes(5)) { continue }
            if ($x.Kind -eq 'BLOCKED') { $msg.BLOCKED = $x.Reason } else { $msg[$x.Kind] = $true }
        }
        $branch = $branches.Contains($id)
        $alert = $true
        if ($null -ne $msg.BLOCKED) {
            $state = 'BLOCKED'; $detail = 'motivo: ' + $msg.BLOCKED
            if ($msg.BLOCKED -eq '') { $detail = 'motivo non indicato' }
        }
        elseif ($msg.REPORT -and $branch) { $state = 'DONE'; $detail = 'REPORT ricevuto, ramo presente'; $alert = $false }
        elseif (-not $msg.ACK) {
            if ($age -gt $ackMin) { $state = 'NOACK'; $detail = "nessun ACK dopo $age min" }
            else { $state = 'PENDING'; $detail = "in attesa di ACK ($age min)"; $alert = $false }
        }
        elseif ($branch) { $state = 'WORKING'; $detail = "ramo presente, nessun REPORT ($age min)"; $alert = $false }
        elseif ($msg.REPORT) { $state = 'NOBRANCH'; $detail = "REPORT ricevuto ma ramo task/$id assente" }
        elseif ($age -gt $lateMin) { $state = 'LATE'; $detail = "ACK ma nessun ramo dopo $age min" }
        else { $state = 'STARTED'; $detail = "ACK, ramo non ancora presente ($age min)"; $alert = $false }
        if ($alert) { $alerts++ }
        $line = "{0} {1} {2}" -f $id, $state, (Clean $detail)
        if ($state -eq 'DONE') { $done++; $line += " next: stato.py cloud-end $id --usd <USD>" }
        if ($state -eq 'WORKING') { $working++ }
        Write-Output $line
    }
    Write-Output ("SUMMARY alerts={0} done={1} working={2}" -f $alerts, $done, $working)
    if ($alerts -gt 0) { exit 1 }
    if ($done -gt 0) { exit 3 }
    exit 0
}
catch {
    Fail ("unexpected error: " + (Clean $_.Exception.Message))
}
